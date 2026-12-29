using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using JueMingR.Infrastructure.Companions;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Net;
using Terraria.Net.Sockets;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionCraftWireChecks
    {
        private static List<byte[]> contents;
        private static List<byte[]> actorReplies;
        private static bool capturePrimaryClose, capturePrimaryPing;
        private static int captureBossSlot = -1;
        private static int primaryRecipient, actorRecipient;
        internal enum QuitCase { Approval, DenialAfterEof, FrozenPrefix, ForeignReply, AfterQuitSeal, ApprovalWithFullBag,
            ReplacedPrimary, UpdateAfterEof, SessionEnd, SlotReuse, SlotBudget, ReviveEnded, ReviveRefused, ReviveAccepted }

        internal static void RunCraftDeath(object host, Player human, Player body) => RunWithChest(host, human, body, craftDeath: true);

        internal static void RunCraftQuit(object host, Player human, Player body, QuitCase scenario, Action<Action> quit) =>
            RunWithChest(host, human, body, quitCase: scenario, quit: quit);

        private static void RunWithChest(object host, Player human, Player body, bool craftDeath = false,
            QuitCase? quitCase = null, Action<Action> quit = null)
        {
            var actor = Call(host, "Owned", body);
            var feet = body.Bottom.ToTileCoordinates();
            int x = feet.X + 3, y = feet.Y - 2;
            int slot = Array.FindIndex(Main.chest, chest => chest == null);
            var saved = new Tile[2, 2];
            bool nearby = Player.Settings.CraftFromNearbyChests;
            Require(slot >= 0 && body.difficulty == 0 && WorldGen.InWorld(x, y, 5), "real host has a classic body and room for its isolated adjacent chest");
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                {
                    saved[dx, dy] = Main.tile[x + dx, y + dy];
                    var tile = new Tile { type = TileID.Containers, frameX = (short)(dx * 18), frameY = (short)(dy * 18) };
                    tile.active(true);
                    Main.tile[x + dx, y + dy] = tile;
                }
            try
            {
                Player.Settings.CraftFromNearbyChests = true;
                var chest = Chest.CreateWorldChest(slot, x, y);
                Run(host, actor, body, human, chest, Call(host, "CaptureTaskSendAnchor", human),
                    craftDeath: craftDeath, quitCase: quitCase, quit: quit);
            }
            finally
            {
                if (Main.chest[slot] != null) Chest.RemoveChest(slot);
                for (int dx = 0; dx < 2; dx++)
                    for (int dy = 0; dy < 2; dy++) Main.tile[x + dx, y + dy] = saved[dx, dy];
                Player.Settings.CraftFromNearbyChests = nearby;
            }
        }

        internal static void Run(object host, object actor, Player body, Player human, Chest chest, object anchor,
            bool chestRevival = false, bool craftDeath = false, QuitCase? quitCase = null, Action<Action> quit = null)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var oldClients = Netplay.Clients;
            var oldBuffers = NetMessage.buffer;
            var oldSocket = Netplay.Connection.Socket;
            var oldArchivePrimary = GetOptional(host, "ownerArchivePrimary");
            var oldArchiveSocket = GetOptional(host, "ownerArchiveSocket");
            var oldSections = Main.sectionManager;
            int oldMode = Main.netMode, oldPlayer = Main.myPlayer, oldState = Netplay.Connection.State;
            bool oldDedServ = Main.dedServ, oldTerminating = Netplay.Connection.PendingTermination;
            var oldChestGel = chest.item[0];
            var oldInventory = body.inventory.ToArray();
            var oldCursor = Main.mouseItem;
            var sent = new List<byte[]>();
            var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var connection = Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { new Action<byte[]>(sent.Add), new Action(() => { }) }, null);
            var observerType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.ChestLocator.ChestReceiveObserver", true);
            var observer = observerType.GetField("current", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Require(observer != null && (bool)Get(observer, "Ready"), "live NativeProbe uses the product's actual closed-chest receiver");
            var listener = new TcpListener(IPAddress.Loopback, 0);
            TcpClient primary = null, serverPrimary = null, assistant = null, serverAssistant = null;
            var wire = new Harmony("JueMingR.Tests.NativeCompanionCraftWire");
            listener.Start();
            try
            {
                contents = new List<byte[]>();
                actorReplies = new List<byte[]>();
                primaryRecipient = human.whoAmI;
                actorRecipient = body.whoAmI;
                wire.Patch(AccessTools.Method(typeof(NetMessage), "SendPacket"), prefix: new HarmonyMethod(typeof(NativeCompanionCraftWireChecks), nameof(CaptureChest))
                { priority = Priority.First, before = new[] { "JueMingR.Tests.QuickItemOutlets" } });
                var address = (IPEndPoint)listener.LocalEndpoint;
                primary = new TcpClient();
                primary.Connect(address);
                serverPrimary = listener.AcceptTcpClient();
                assistant = new TcpClient();
                assistant.Connect(address);
                serverAssistant = listener.AcceptTcpClient();
                primary.ReceiveTimeout = assistant.ReceiveTimeout = 3500;
                Main.sectionManager = new WorldSections(Math.Max(2, Main.maxSectionsX), Math.Max(2, Main.maxSectionsY));
                Main.sectionManager.SetAllSectionsLoaded();
                NetMessage.buffer = Enumerable.Range(0, 257).Select(i => new MessageBuffer { whoAmI = i }).ToArray();
                // The original server's broadcast loop examines the state of
                // unused clients as well. Real Netplay initializes every slot.
                Netplay.Clients = Enumerable.Range(0, 256).Select(i => new RemoteClient { Id = i }).ToArray();
                Netplay.Clients[human.whoAmI] = Program.CreateRemoteClient(human.whoAmI, 10, new TcpSocket(serverPrimary));
                Netplay.Clients[body.whoAmI] = Program.CreateRemoteClient(body.whoAmI, 10, new TcpSocket(serverAssistant));
                NetMessage.buffer[human.whoAmI].broadcast = true;
                Netplay.Connection.Socket = new TcpSocket(primary);
                Netplay.Connection.PendingTermination = false;
                Netplay.Connection.State = 10;
                if (NetManager.Instance.GetModule<CraftingRequests.NetCraftingRequestsModule>() == null) Terraria.Initializers.NetworkInitializer.Load();
                Set(actor, "Connection", connection);

                var replica = new Player { whoAmI = body.whoAmI, active = true };
                void Server()
                { Main.netMode = 2; Main.dedServ = true; Main.myPlayer = 255; Main.player[body.whoAmI] = replica; }
                void Client()
                { Main.netMode = 1; Main.dedServ = false; Main.myPlayer = human.whoAmI; Main.player[body.whoAmI] = body; }
                int Count(int type) => body.inventory.Where(item => item.type == type).Sum(item => item.stack);
                void VerifiedChest()
                {
                    contents.Clear();
                    Server();
                    NetMessage.SendChestContentsTo(chest.index, human.whoAmI);
                    Client();
                    Call(observer, "Update");
                    Require(contents.Count == chest.maxItems + 1, "original chest serializer gives the exact capacity and every slot to the primary");
                    foreach (byte[] frame in contents) Decode(NetMessage.buffer[256], frame);
                    Call(observer, "Update");
                }
                CompanionTaskSnapshot Start(bool tail = false)
                {
                    var step = new CompanionTaskStep("craft_item", new Dictionary<string, object> { ["item_type"] = (int)ItemID.Torch,
                        ["amount"] = 3, ["allow_nearby"] = true });
                    var steps = tail ? new[] { step, new CompanionTaskStep("stand_by", null) } : new[] { step };
                    return (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "原版服务器制作确认", steps, anchor, Guid.NewGuid());
                }
                var profiles = Get(host, "profiles");
                bool CraftFrame(byte[] packet) => packet[2] == MessageID.NetModules && BitConverter.ToUInt16(packet, 3) ==
                    NetManager.Instance.GetId<CraftingRequests.NetCraftingRequestsModule>();
                CompanionTaskSnapshot Snapshot(Guid id) => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, id);
                byte[] Issue(object issuer, List<byte[]> frames)
                {
                    frames.Clear();
                    var pendingJob = GetOptional(issuer, "TaskWork");
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", issuer);
                    var protectedRevision = (CompanionProfile)Get(issuer, "Profile");
                    var taskView = pendingJob == null ? null : (CompanionTaskSnapshot)Get(pendingJob, "View");
                    Require(protectedRevision.CraftResultUnconfirmed && !frames.Any(CraftFrame),
                        "no world craft request leaves before its same-avatar post-debit revision is confirmed. State=" +
                        taskView?.State + " detail=" + taskView?.Detail);
                    WaitForArchive(profiles, protectedRevision);
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", issuer);
                    return frames.Single(CraftFrame);
                }
                byte[] ServerResponse(byte[] frame)
                {
                    Server();
                    try
                    {
                        Decode(NetMessage.buffer[body.whoAmI], frame);
                        var reply = ReadFrame(assistant.GetStream());
                        Require(CraftFrame(reply) && reply.Length == 6 && reply[5] <= 1, "real original server replies with one craft-module bool");
                        return reply;
                    }
                    finally { Client(); }
                }
                void QueueResponse(byte[] frame) => Call(connection, "ReceiveRelay", frame);
                void Receive(byte[] frame)
                {
                    QueueResponse(ServerResponse(frame));
                    Call(host, "PumpConnection", actor);
                }

                if (quitCase is QuitCase scenario)
                {
                    for (int i = 0; i < 58; i++) body.inventory[i] = new Item();
                    body.inventory[5] = new Item(ItemID.Wood) { stack = 2 };
                    chest.item[0] = new Item(ItemID.Gel) { stack = 3 };
                    body.releaseUseItem = true;
                    VerifiedChest();
                    // The fixture deploys locally before attaching this
                    // original client socket. Bind the real archive identity.
                    Call(host, "UpdateArchiveIdentity");
                    if(scenario==QuitCase.ReviveEnded || scenario==QuitCase.ReviveRefused || scenario==QuitCase.ReviveAccepted)
                    {
                        NativeCompanionCraftQuitChecks.CheckRevive(host,actor,connection,body,scenario,sent,wire);
                        quit(null);
                        Require(!body.active && (bool)Get(actor,"CloseCaptured"),"revive outcome reaches final capture");
                        var snapshot=(CompanionProfile)Get(actor,"Profile");
                        WaitForArchive(profiles,snapshot);
                        VerifyArchiveReopen(profiles,snapshot,reopened=>Require(reopened.dead==(scenario==QuitCase.ReviveEnded),
                            "reloaded original life follows the actual spawn even after send refusal"),reopenRoot:Terraria.Program.SavePath);
                        return;
                    }
                    var task = Start(tail: true);
                    Require(task.IsActive, "craft exit fixture admits the original task: " + task.Detail);
                    byte[] quitRequest = Issue(actor, sent);
                    Require(Count(ItemID.Wood) == 1 && Count(ItemID.Torch) == 0,
                        "real client submits one protected debit before quitting");
                    bool denied = scenario == QuitCase.DenialAfterEof;
                    if (denied) chest.item[0] = new Item(); // Server stock went away after the client's chest snapshot.
                    byte[] reply = ServerResponse(quitRequest);
                    Require((reply[5] == 0) == denied && (denied || chest.item[0].stack == 2),
                        "the real server decides whether this request has the required chest item");
                    bool full = scenario == QuitCase.ApprovalWithFullBag;
                    if (full)
                        for (int i = 0; i < 58; i++) if (i != 5) body.inventory[i] = new Item(ItemID.DirtBlock);
                    using (var foreign = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new object[] { new Action<byte[]>(_ => { }), new Action(() => { }) }, null))
                    {
                        Action appendAfterSeal = null;
                        bool approved = scenario == QuitCase.Approval || scenario == QuitCase.SessionEnd || scenario == QuitCase.UpdateAfterEof;
                        bool slotReuse=scenario==QuitCase.SlotReuse || scenario==QuitCase.SlotBudget;
                        bool replacedPrimary = scenario == QuitCase.ReplacedPrimary;
                        approved |= scenario==QuitCase.SlotReuse;
                        byte[] fish = slotReuse || approved || denied || replacedPrimary || scenario == QuitCase.AfterQuitSeal ?
                            NativeCompanionCraftQuitChecks.StageFish(host, actor, body) : null;
                        if(slotReuse)
                        {
                            Set(actor,"PrimarySlotConfirmed",true);Set(actor,"BirthSubmitted",true);Set(actor,"PrimarySlotSawJoin",true);
                            QueueOrdinaryFrames(connection,scenario==QuitCase.SlotBudget?96:94);
                            QueueResponse(reply);QueueResponse(fish);
                        }
                        else if (approved || denied || full || replacedPrimary)
                        {
                            QueueOrdinaryFrames(connection, 96);
                            if (approved || replacedPrimary) QueueResponse(fish);
                            QueueResponse(reply);
                            if (denied) QueueResponse(fish);
                            if (denied) Call(connection, "Disconnect", "隔离制作退出 EOF");
                            if (scenario == QuitCase.Approval) QueueResponse(reply); // A duplicate cannot credit a later batch.
                        }
                        else if (scenario == QuitCase.FrozenPrefix)
                        {
                            for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                            QueueOrdinaryFrames(connection, 97);
                            Call(host, "PumpConnection", actor);
                            QueueResponse(reply);
                            Require((int)Get(connection, "BufferedReceiveCount") == 2,
                                "the deadline's first pump left one eligible frame before the late bool");
                        }
                        else if (scenario == QuitCase.ForeignReply)
                        {
                            Call(foreign, "ReceiveRelay", reply);
                            NativeCompanionCraftQuitChecks.CheckFishTimeout(host, actor, body, connection);
                            Require((int)Get(foreign, "BufferedReceiveCount") == 1, "the actor pump leaves the foreign relay intact");
                        }
                        else appendAfterSeal = () => { QueueResponse(reply); QueueResponse(fish); };

                        var original = Snapshot(task.TaskId).Attempts.Single();
                        Require(original.Issued && original.Completed == 0 && (bool)Call(host, "CraftAwaiting", actor) &&
                            (bool)Call(host, "ArchiveIdentityCurrent"),
                            "no normal receive pump has consumed the original bool before SaveAndQuit");
                        int beforeQuitSends = sent.Count;
                        if(slotReuse)
                        {
                            int slot=body.whoAmI;
                            Require(!(bool)Call(host,"AcceptPrimarySlotChange",actor,slot,false) && (bool)Get(connection,"Finished"),
                                "old stream sealed before same-slot reuse");
                            if(scenario==QuitCase.SlotBudget)Call(host,"PumpConnection",actor);
                            Require((bool)Call(host,"AcceptPrimarySlotChange",actor,slot,true) &&
                                !ReferenceEquals(Main.player[slot],body) && body.inventory[45].stack==(approved?7:19),
                                "replacement settles its predecessor only inside the 96-frame budget");
                        }
                        quit(appendAfterSeal);
                        Require(sent.Count == beforeQuitSends && sent.Count(CraftFrame) == 1 && !body.active &&
                            (bool)Get(actor, "CloseCaptured") && ReferenceEquals(oldCursor, Main.mouseItem),
                            "exit retires the body without sending, repeating production, or changing the human cursor");
                        var job = ((IDictionary)Get(host, "taskLedger"))[task.TaskId];
                        var settled = (CompanionTaskSnapshot)Get(job, "View");
                        var attempt = settled.Attempts.Single();
                        string expectedState = approved ? "succeeded" : denied ? "failed" : "unconfirmed";
                        int expectedWood = denied ? 2 : 1, expectedTorch = approved ? 3 : 0;
                        var final = (CompanionProfile)Get(actor, "Profile");
                        WaitForArchive(profiles, final);
                        VerifyArchiveReopen(profiles, final, reopened =>
                        {
                            int wood = reopened.inventory.Where(item => item.type == ItemID.Wood).Sum(item => item.stack);
                            int torches = reopened.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack);
                            if (fish != null)
                            {
                                bool afterQuitSeal = scenario == QuitCase.AfterQuitSeal || replacedPrimary || scenario==QuitCase.SlotBudget;
                                Require(reopened.inventory[45].type == ItemID.Damselfish && reopened.inventory[45].stack == (afterQuitSeal ? 19 : 7) &&
                                    final.FishingDepositUnconfirmedSlots == (afterQuitSeal ? 1UL << 45 : 0UL),
                                    "frame 97 and adjacent craft receipt share one sealed FIFO, post-seal fish stays local: " + scenario);
                            }
                            Console.WriteLine("CRAFT SAVE AND QUIT reopened " + scenario + " wood=" + wood + " torches=" + torches +
                                " attempt=" + attempt.State + " unconfirmed=" + final.CraftResultUnconfirmed);
                            Require(wood == expectedWood && torches == expectedTorch,
                                scenario + " expected reopened wood=" + expectedWood + " torches=" + expectedTorch);
                        }, reopenRoot: Terraria.Program.SavePath);
                        Require(attempt.AttemptId == original.AttemptId && attempt.Issued && attempt.State == expectedState &&
                            attempt.Completed == expectedTorch && final.CraftResultUnconfirmed == !(approved || denied) && !settled.IsActive,
                            scenario + " keeps exactly the original attempt and uncertainty, with no scheduled tail: " + attempt.State);
                        Console.WriteLine("PASS CRAFT SAVE AND QUIT " + scenario + " attempt=" + attempt.State +
                            " wood=" + expectedWood + " torches=" + expectedTorch + " craft-sends=1");
                    }
                    return;
                }

                if (craftDeath)
                {
                    var feet = body.Bottom;
                    var velocity = body.velocity;
                    var overflow = Main.item[Main.maxItems];
                    int overflowReuse = Main.timeItemSlotCannotBeReusedFor[Main.maxItems];
                    void ResetIngredients()
                    {
                        for (int i = 0; i < 58; i++) body.inventory[i] = new Item();
                        body.inventory[5] = new Item(ItemID.Wood) { stack = 2 };
                        chest.item[0] = new Item(ItemID.Gel) { stack = 3 };
                        body.releaseUseItem = true;
                        VerifiedChest();
                    }
                    void Die()
                    {
                        long previous = (long)Get(actor, "Generation");
                        body.KillMe(PlayerDeathReason.ByCustomReason("隔离原版制作回执"), 999, 0);
                        Require(body.dead && body.respawnTimer > 0 && previous != (long)Get(actor, "Generation") &&
                            ReferenceEquals(Get(actor, "Body"), body) && ReferenceEquals(Get(actor, "Connection"), connection),
                            "native KillMe renews the original body activation, not its connection");
                    }
                    void Revive()
                    {
                        int limit = body.respawnTimer + 30;
                        for (int i = 0; body.dead && i < limit; i++)
                        {
                            NativeQuickItemChecks.BeginWorldStep();
                            body.Update(body.whoAmI);
                            Call(host, "PumpConnection", actor);
                        }
                        Require(!body.dead && ReferenceEquals(Get(actor, "Body"), body) && ReferenceEquals(Get(actor, "Connection"), connection),
                            "native body update revives the same softcore actor on the original socket");
                        body.Bottom = feet;
                        body.velocity = Microsoft.Xna.Framework.Vector2.Zero;
                        Call(Get(actor, "Behavior"), "PositionChanged", body);
                        // Only new commands use the replacement execution activation.
                        identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                            (long)Get(actor, "Generation"), profile.DataEpoch);
                        anchor = Call(host, "CaptureTaskSendAnchor", human);
                    }
                    void CheckSave(bool uncertain, int wood, int torches, bool checkBackup = false)
                    {
                        var revision = (CompanionProfile)Get(actor, "Profile");
                        Require(revision.CraftResultUnconfirmed == uncertain && Count(ItemID.Wood) == wood && Count(ItemID.Torch) == torches &&
                            ReferenceEquals(oldCursor, Main.mouseItem), "the live result and its uncertainty share the exact saved revision");
                        WaitForArchive(profiles, revision);
                        VerifyArchiveReopen(profiles, revision, copy => Require(
                            copy.inventory.Where(item => item.type == ItemID.Wood).Sum(item => item.stack) == wood &&
                            copy.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack) == torches,
                            "the original character body reload has the exact native debit, refund or grant"), checkBackup);
                    }
                    try
                    {
                        ResetIngredients();
                        var approve = Start(tail: true);
                        byte[] craftRequest = Issue(actor, sent);
                        var reply = ServerResponse(craftRequest);
                        Require(reply[5] == 1 && chest.item[0].stack == 2 && Count(ItemID.Wood) == 1 && Count(ItemID.Torch) == 0,
                            "the original server approves and debits once before the recorded result reaches the body");
                        Die();
                        Guid originalAttempt = Snapshot(approve.TaskId).Attempts.Single().AttemptId;
                        QueueResponse(reply); QueueResponse(reply);
                        Call(host, "PumpConnection", actor);
                        var settled = Snapshot(approve.TaskId);
                        Require(body.dead && settled.State == "cancelled" && settled.Attempts.Single().AttemptId == originalAttempt &&
                            settled.Attempts.Single().State == "succeeded" && settled.Attempts.Single().Completed == 3 && sent.Count(CraftFrame) == 1,
                            "one real approval lands in the dead body, updates only the retired attempt, and never runs its original next step");
                        CheckSave(false, 1, 3);
                        Revive();
                        Require(Count(ItemID.Torch) == 3, "original Spawn does not repay or erase the dead-body grant");

                        ResetIngredients();
                        Set(actor, "CraftResultEvidenceUpdate", (bool?)true); // An earlier unknown result must not be cleared by this denial.
                        var deny = Start();
                        craftRequest = Issue(actor, sent);
                        chest.item[0] = new Item();
                        reply = ServerResponse(craftRequest);
                        Require(reply[5] == 0 && Count(ItemID.Wood) == 1, "the original server denies when the real chest no longer contains its material");
                        Die();
                        Revive();
                        var newer = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "复活后独立待命",
                            new[] { new CompanionTaskStep("stand_by", null) }, anchor, Guid.NewGuid());
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "PumpTask", actor);
                        var newControl = Get(actor, "TaskControlId");
                        using (var foreign = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                            new object[] { new Action<byte[]>(_ => { }), new Action(() => { }) }, null))
                        {
                            Call(foreign, "ReceiveRelay", reply);
                            Call(host, "ConsumeTaskCraftResponse", actor, foreign, Call(foreign, "Receive"), 0);
                            Require(Count(ItemID.Wood) == 1, "the identical original denial from a different FIFO cannot refund the saved debit");
                        }
                        QueueResponse(reply); QueueResponse(reply);
                        Call(host, "PumpConnection", actor);
                        settled = Snapshot(deny.TaskId);
                        Require(settled.State == "cancelled" && settled.Attempts.Single().State == "failed" && settled.Attempts.Single().Completed == 0 &&
                            Snapshot(newer.TaskId).State == "succeeded" && Equals(newControl, Get(actor, "TaskControlId")) && sent.Count(CraftFrame) == 1,
                            "after native revival the old denial updates only its own attempt, not the replacement control");
                        CheckSave(true, 2, 0);

                        ResetIngredients();
                        var unsent = Start();
                        sent.Clear();
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "PumpTask", actor);
                        Require(!sent.Any(CraftFrame) && Count(ItemID.Wood) == 1, "death cuts a genuinely prepared but not sent debit");
                        Die();
                        Require(!Snapshot(unsent.TaskId).IsActive && !Snapshot(unsent.TaskId).Attempts.Single().Issued &&
                            sent.All(p => !CraftFrame(p)) && chest.item[0].stack == 3,
                            "pre-KillMe uses native unsent refund without making any network request");
                        CheckSave(true, 2, 0);
                        Revive();

                        ResetIngredients();
                        Set(actor, "CraftResultEvidenceUpdate", (bool?)false); // Isolate this new overflow marker from the prior one.
                        var full = Start();
                        craftRequest = Issue(actor, sent);
                        for (int i = 0; i < 58; i++) if (i != 5) body.inventory[i] = new Item(ItemID.DirtBlock);
                        reply = ServerResponse(craftRequest);
                        Require(reply[5] == 1 && chest.item[0].stack == 2 && !body.inventory.Take(58).Any(item => item.IsAir),
                            "this true approval is delivered to a body that now has no product slot");
                        QueueOrdinaryFrames(connection, 96);
                        QueueResponse(reply);
                        Call(connection, "Disconnect", "隔离测试：批准已排队后 EOF");
                        Call(host, "PumpConnection", actor);
                        Require((bool)Call(host, "CraftAwaiting", actor), "one bounded EOF pump preserves the already received result behind frame 96");
                        Call(host, "PumpConnection", actor);
                        settled = Snapshot(full.TaskId);
                        Require(settled.State == "unconfirmed" && settled.Attempts.Single().Completed == 0 &&
                            sent.Count(CraftFrame) == 1 && !sent.Any(p => p[2] == MessageID.SyncItem),
                            "native overflow after EOF cannot publish a world drop or turn GrantItem into reliable production");
                        CheckSave(true, 1, 0, checkBackup: true);

                        // Independent new receive queue for the deadline case;
                        // the preceding fixture's actual EOF is not rewound.
                        Call(connection, "Dispose");
                        connection = Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                            new object[] { new Action<byte[]>(sent.Add), new Action(() => { }) }, null);
                        Set(actor, "Connection", connection);
                        ResetIngredients();
                        var expired = Start();
                        craftRequest = Issue(actor, sent);
                        reply = ServerResponse(craftRequest);
                        Require(reply[5] == 1 && chest.item[0].stack == 2, "a genuine authority response will be delayed beyond the ingressed prefix");
                        for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                        QueueOrdinaryFrames(connection, 192);
                        Call(host, "PumpConnection", actor);
                        Require((bool)Call(host, "CraftAwaiting", actor), "one saturated pump leaves the already admitted prefix to scan");
                        Die();
                        QueueResponse(reply); QueueOrdinaryFrames(connection, 96);
                        Call(host, "PumpConnection", actor);
                        Require(!(bool)Call(host, "CraftAwaiting", actor) && !(bool)Get(connection, "Finished") &&
                            (int)Get(connection, "BufferedReceiveCount") == 97,
                            "a full second batch exhausts the original cutoff without extending it, even across death into a busy live stream");
                        Call(host, "PumpConnection", actor); Call(host, "PumpConnection", actor);
                        settled = Snapshot(expired.TaskId);
                        Require(settled.Attempts.Single().State == "unconfirmed" && settled.Attempts.Single().Completed == 0 && sent.Count(CraftFrame) == 1,
                            "the real bool enqueued after the cutoff cannot credit the dead body or trigger another craft");
                        CheckSave(true, 1, 0);
                        Console.WriteLine("PASS original craft authority: same-body death and revival, original FIFO/attempt only, unsent refund, EOF overflow and finite live deadline.");
                    }
                    finally
                    {
                        body.Bottom = feet;
                        body.velocity = velocity;
                        Main.item[Main.maxItems] = overflow;
                        Main.timeItemSlotCannotBeReusedFor[Main.maxItems] = overflowReuse;
                    }
                    return;
                }

                for (int i = 0; i < 58; i++) body.inventory[i] = new Item();
                body.inventory[5] = new Item(ItemID.Wood) { stack = 2 };
                chest.item[0] = new Item(ItemID.Gel) { stack = 3 };
                VerifiedChest();
                var accepted = Start();
                byte[] request = Issue(actor, sent);
                Require(Snapshot(accepted.TaskId).State == "waiting" && Count(ItemID.Wood) == 1 && Count(ItemID.Torch) == 0 && chest.item[0].stack == 3,
                    "native client debits local ingredient once and grants no product before remote approval");
                Receive(request);
                Require(Snapshot(accepted.TaskId).State == "succeeded" && Count(ItemID.Torch) == 3 && chest.item[0].stack == 2 &&
                    ReferenceEquals(oldCursor, Main.mouseItem), "original server debits its chest and receipt gives the actual actor its product");

                VerifiedChest();
                var rejected = Start();
                request = Issue(actor, sent);
                Require(Count(ItemID.Wood) == 0 && Count(ItemID.Torch) == 3, "second client request has its own outstanding resource debit");
                chest.item[0] = new Item(); // Another legal server action exhausted this source before request consumption.
                Receive(request);
                Require(Snapshot(rejected.TaskId).State == "failed" && Count(ItemID.Wood) == 1 && Count(ItemID.Torch) == 3,
                    "actual original server denial triggers native refund for only the second attempt");
                Console.WriteLine("PASS true Terraria craft NetModule writer, server chest debit/denial, role-bound product, and native local refund.");

                VerifiedChest();
                var sourceReport = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "resource_sources",
                    new Dictionary<string, object> { ["item_type"] = (int)ItemID.StoneBlock }, anchor);
                Require(sourceReport.Value?.StartsWith("chest:", StringComparison.Ordinal) == true && sourceReport.Completed == 6,
                    "authoritatively received current chest supplies the requested source: " + sourceReport.Detail);
                void PumpBox()
                { NativeQuickItemChecks.BeginWorldStep(); Call(host, "PumpTask", actor); }
                (Guid id, byte[] frame) WriteBox(bool deposit, int type = ItemID.StoneBlock, byte[] ambiguous = null)
                {
                    var step = new CompanionTaskStep("transfer_item", new Dictionary<string, object> {
                        ["item_type"] = type, ["amount"] = 1,
                        ["source"] = deposit ? "self_inventory" : sourceReport.Value,
                        ["destination"] = deposit ? sourceReport.Value : "self_inventory" });
                    var box = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "真正服务器箱子转移",
                        new[] { step }, anchor, Guid.NewGuid());
                    sent.Clear();
                    PumpBox();
                    Require(sent.Any(packet => packet[2] == 31) && !sent.Any(packet => packet[2] == 32),
                        "opening goes through the actor's original connection before storage writes: " + Snapshot(box.TaskId).Detail);
                    actorReplies.Clear();
                    Server();
                    foreach (var packet in sent.Where(packet => packet[2] == 154 || packet[2] == 31)) Decode(NetMessage.buffer[actorRecipient], packet);
                    Require(replica.chest == chest.index && actorReplies.Any(packet => packet[2] == 33),
                        "original server assigned this socket an open chest");
                    Client();
                    foreach (var response in actorReplies) Call(connection, "ReceiveRelay", response);
                    Call(host, "PumpConnection", actor);
                    sent.Clear();
                    PumpBox();
                    if (ambiguous != null)
                    {
                        Require(Snapshot(box.TaskId).State == "waiting" && !sent.Any(packet => packet[2] == 32) &&
                            !body.inventoryChestStack.Any(held => held), "same result waits beyond the new actor snapshot without locking the bag");
                        contents.Clear();
                        capturePrimaryPing = true;
                        try { Call(host, "FlushSource", (object)null); }
                        finally { capturePrimaryPing = false; }
                        byte[] fence = contents.Single(packet => packet[2] == 154);
                        contents.Clear();
                        Server(); Decode(NetMessage.buffer[primaryRecipient], fence); Client();
                        var pong = contents.Single(packet => packet[2] == 154);
                        // Inject a matching old 32 ahead of the ordered pong.
                        // Restore this fixture's shared primary/server cell.
                        var before = chest.item[1].Clone();
                        Decode(NetMessage.buffer[256], ambiguous);
                        PumpBox();
                        Require(Count(type) == 0 && !sent.Any(packet => packet[2] == 32) &&
                            Snapshot(box.TaskId).State == "waiting", "an old matching primary update cannot credit or send the new withdrawal");
                        chest.item[1] = before;
                        Decode(NetMessage.buffer[256], pong);
                        PumpBox();
                    }
                    if (deposit)
                    {
                        Require(!sent.Any(packet => packet[2] == 32) &&
                            ((CompanionProfile)Get(actor, "Profile")).FishingDepositUnconfirmedSlots != 0,
                            "pending deposit source is preserved in the normal archive before network dispatch");
                        NativeQuickItemChecks.Until(() => { Call(profiles, "Pump"); return (bool)Call(profiles, "IsSaved", profile.Id); });
                        PumpBox();
                    }
                    Require(Snapshot(box.TaskId).State == "waiting" && sent.Count(packet => packet[2] == 32) == 1,
                        "original sender produced exactly one chest update: " + Snapshot(box.TaskId).Detail);
                    return (box.TaskId, sent.Single(packet => packet[2] == 32));
                }
                int ConsumeBox(byte[] sentFrame)
                {
                    contents.Clear();
                    int slot = sentFrame[5];
                    var primaryBefore = chest.item[slot].Clone();
                    Server();
                    try
                    {
                        Decode(NetMessage.buffer[actorRecipient], sentFrame);
                        return chest.item[slot].stack;
                    }
                    finally
                    {
                        // The fixture shares native globals. Restore the
                        // separate primary view until its reader gets 32.
                        Client();
                        chest.item[slot] = primaryBefore;
                    }
                }
                void CloseBox()
                {
                    var release = sent.Last(packet => packet[2] == 33);
                    Server(); Decode(NetMessage.buffer[actorRecipient], release); Client();
                    Require(replica.chest == -1, "the real server processes the release of the actor's chest lease");
                }

                var pull = WriteBox(deposit: false);
                Require(Count(ItemID.StoneBlock) == 0 && chest.item[1].stack == 6 && body.inventoryChestStack.Any(held => held),
                    "real sender reserves the exact bag destination without crediting it before server consumption");
                int heldSlot = Array.FindIndex(body.inventoryChestStack, held => held);
                int humanEmpty = Array.FindIndex(human.inventory, item => item.IsAir);
                bool oldHumanBit = human.inventoryChestStack[humanEmpty];
                try
                {
                    human.inventoryChestStack[humanEmpty] = true;
                    human.IsStackingItems();
                    Require(!human.inventoryChestStack[humanEmpty], "the human's original empty lock cleanup is untouched");
                }
                finally { human.inventoryChestStack[humanEmpty] = oldHumanBit; }
                Require(body.inventory[heldSlot].IsAir && body.IsStackingItems() && body.HasLockedInventory() &&
                    body.inventoryChestStack[heldSlot], "the original lock queries must not clear an in-flight empty AI destination");
                int priorLoadout = body.CurrentLoadoutIndex;
                var gear = Get(Get(actor, "FishingLine"), "Gear");
                int priorManual = (int)Get(gear, "ManualLoadout");
                try
                {
                    Require((bool)Call(host, "TrySwitchCompanionLoadout", profile.Id, (priorLoadout + 1) % body.Loadouts.Length) &&
                        body.CurrentLoadoutIndex == priorLoadout && body.inventoryChestStack[heldSlot],
                        "the actual F5 loadout command waits instead of cancelling the empty reservation");
                }
                finally { Set(gear, "ManualLoadout", priorManual); }
                // A transient mirror loss cannot remove ownership from the
                // actual pickup consumer or invalidate a valid server receipt.
                body.inventoryChestStack[heldSlot] = false;
                var pickup = typeof(Player).GetMethod("GetItem_FillEmptyInventorySlot", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(!(bool)pickup.Invoke(body, new object[] { new Item(ItemID.StoneBlock), GetItemSettings.PickupItemFromWorld,
                    new Item(ItemID.StoneBlock), heldSlot }) && body.inventory[heldSlot].IsAir,
                    "the actual native pickup scanner leaves the pending empty destination available");
                Require(ConsumeBox(pull.frame) == 5 && contents.Count == 1, "original server applied the exact new chest stack and relayed it");
                Require(Count(ItemID.StoneBlock) == 0 && chest.item[1].stack == 6,
                    "the server consuming 32 does not bypass the still-pending primary receipt");
                Require(((CompanionTaskSnapshot)Call(host, "PauseTask", identity, pull.id, true)).State == "paused",
                    "pause can arrive while the primary receipt is outstanding");
                Decode(NetMessage.buffer[256], contents[0]);
                Decode(NetMessage.buffer[256], contents[0]);
                Require(Snapshot(pull.id).State == "succeeded" && Count(ItemID.StoneBlock) == 1 && chest.item[1].stack == 5 && body.chest == -1,
                    "actual authoritative relay settles the already sent write while paused and releases the body chest lease");
                CloseBox();

                var push = WriteBox(deposit: true);
                Require(Count(ItemID.StoneBlock) == 1 && chest.item[1].stack == 5,
                    "a submitted deposit still owns the exact unchanged source");
                var stopped = (CompanionTaskSnapshot)Call(host, "StopTask", profile.OwnerId, profile.Id, (Guid?)push.id);
                Require(stopped.State == "cancelled" && !sent.Any(packet => packet[2] == 33), "stopping leaves the already issued operation awaiting its own reply");
                Require(ConsumeBox(push.frame) == 6 && contents.Count == 1 && chest.item[1].stack == 5 && Count(ItemID.StoneBlock) == 1,
                    "the server accepted the deposit while the real bag still awaits receipt");
                Decode(NetMessage.buffer[256], contents[0]);
                Decode(NetMessage.buffer[256], contents[0]);
                var late = Snapshot(push.id);
                Require(late.State == "cancelled" && late.Attempts.Single().Completed == 1 && Count(ItemID.StoneBlock) == 0 &&
                    ((CompanionProfile)Get(actor, "Profile")).FishingDepositUnconfirmedSlots == 0 && !body.inventoryChestStack.Any(held => held),
                    "duplicate late original replies settle only the cancelled task's own deposit and clear exactly its saved mask");
                CloseBox();

                var rejectedPull = WriteBox(deposit: false);
                try
                {
                    Main.chest[chest.index] = null;
                    ConsumeBox(rejectedPull.frame);
                    Require(contents.Count == 0 && Count(ItemID.StoneBlock) == 0,
                        "the real server ignores a missing chest and the backpack remains unchanged");
                }
                finally { Main.chest[chest.index] = chest; }
                for (int i = 0; i < 301; i++) NativeQuickItemChecks.BeginWorldStep();
                Call(host, "PumpTaskChestReceipts");
                Require(Snapshot(rejectedPull.id).State == "unconfirmed" && Count(ItemID.StoneBlock) == 0 && chest.item[1].stack == 6 &&
                    sent.Count(packet => packet[2] == 32) == 1,
                    "original rejection preserves both item counts without replay");
                CloseBox();

                // A different result in that very cell can proceed immediately.
                var old43 = body.inventory[43];
                var old44 = body.inventory[44];
                var originalDeposit = body.inventory[44] = new Item(ItemID.StoneBlock);
                var timedDeposit = WriteBox(deposit: true);
                Require(body.inventoryChestStack[44] && ConsumeBox(timedDeposit.frame) == 7 && contents.Count == 1,
                    "different projected result proceeds and is consumed while its primary confirmation is withheld");
                var delayedDeposit = contents[0];
                body.inventory[43] = originalDeposit;
                var newOccupant = body.inventory[44] = new Item(ItemID.StoneBlock);
                for (int i = 0; i < 301; i++) NativeQuickItemChecks.BeginWorldStep();
                Call(host, "PumpTaskChestReceipts");
                Decode(NetMessage.buffer[256], delayedDeposit);
                Require(Snapshot(timedDeposit.id).State == "unconfirmed" && !body.inventoryChestStack.Any(held => held) &&
                    !(bool)Call(host, "TaskChestSourceHeld", actor, 44) && sent.Count(packet => packet[2] == 32) == 1 &&
                    ReferenceEquals(body.inventory[43], originalDeposit) && ReferenceEquals(body.inventory[44], newOccupant) &&
                    Count(ItemID.StoneBlock) == 2 && !(bool)Call(host, "CanStoreFishSource", actor, 43) &&
                    (bool)Call(host, "CanStoreFishSource", actor, 44) && chest.item[1].stack == 7,
                    "late deposit confirmation never debits either item, unlocks the bag and excludes only the moved original from automatic storage");
                CloseBox();
                body.inventory[43] = old43;
                body.inventory[44] = old44;
                chest.item[1].stack = 6;

                if (!chestRevival)
                {
                    var reservedGold = new Item(ItemID.GoldCoin) { stack = 4 };
                    body.inventory[6] = reservedGold;
                    body.inventory[7] = new Item(ItemID.SilverCoin) { stack = 99 };
                    chest.item[2] = new Item(ItemID.GoldCoin) { stack = 2 };
                    var goldPull = WriteBox(deposit: false, type: ItemID.GoldCoin);
                    Require(body.inventoryChestStack[6] && ConsumeBox(goldPull.frame) == 1 && contents.Count == 1,
                        "the original server has debited one gold while the earlier occupied gold slot is still reserved");
                    byte[] pendingGold = contents[0];
                    body.inventory[9] = new Item(ItemID.GoldCoin) { stack = 8 };
                    int dropSlot = Main.maxItems - 1;
                    var oldDrop = Main.item[dropSlot];
                    try
                    {
                        var coin = new WorldItem(new Item(ItemID.SilverCoin)) { whoAmI = dropSlot, position = body.position };
                        Main.item[dropSlot] = coin;
                        Call(body, "PickupItem", coin);
                        Require(coin.IsAir && body.inventory[7].IsAir && body.inventory[9].stack == 9 &&
                            ReferenceEquals(body.inventory[6], reservedGold) && reservedGold.stack == 4,
                            "real 99+1 silver promotion skips only the reserved adjacent gold stack and merges into the legal one");
                    }
                    finally { Main.item[dropSlot] = oldDrop; }
                    Decode(NetMessage.buffer[256], pendingGold);
                    Require(Snapshot(goldPull.id).State == "succeeded" && chest.item[2].stack == 1 && body.inventory[6].stack == 5 &&
                        Count(ItemID.GoldCoin) == 14 && Count(ItemID.SilverCoin) == 0,
                        "the original 32 settles the actual gold debit exactly once; the total remains fifteen gold including the chest");
                    CloseBox();
                }

                if (chestRevival)
                {
                    var deathPull = WriteBox(deposit: false, ambiguous: rejectedPull.frame);
                    int serverCount = ConsumeBox(deathPull.frame);
                    Require(serverCount == 5 && contents.Count == 1 && chest.item[1].stack == 6 && Count(ItemID.StoneBlock) == 0,
                        "the original server has consumed one chest item while the client's actual 32 is still withheld");
                    var delayedReceipt = contents[0];
                    long originalActivation = (long)Get(actor, "Generation");
                    var originalBody = body;
                    int bossSlot = Array.FindIndex(Main.npc, npc => !npc.active);
                    Require(bossSlot >= 0, "the isolated world has room for a boss that blocks original timer skipping");
                    var previousBoss = Main.npc[bossSlot];
                    var boss = new NPC { whoAmI = bossSlot };
                    boss.SetDefaults(NPCID.EyeofCthulhu);
                    boss.active = true;
                    boss.Center = body.Center + new Microsoft.Xna.Framework.Vector2(760, 0);
                    Main.npc[bossSlot] = boss;
                    int closesBeforeRevival = 0, nativeDuration = 0, waited = 0;
                    byte[] leaseClose = null;
                    void ReceiveBossObservation()
                    {
                        captureBossSlot = bossSlot;
                        try
                        {
                            Server();
                            Main.npc[bossSlot] = boss;
                            NetMessage.SendData(MessageID.SyncNPC, human.whoAmI, number: bossSlot);
                            var frame = contents.Single(packet => packet[2] == MessageID.SyncNPC);
                            contents.Remove(frame);
                            Client();
                            Decode(NetMessage.buffer[256], frame);
                        }
                        finally { captureBossSlot = -1; }
                    }
                    try
                    {
                        ReceiveBossObservation();
                        var primaryNpcs = Call(host, "EnterNpcObservation");
                        try
                        {
                            Require(Main.npc[bossSlot].active && Main.npc[bossSlot].type == NPCID.EyeofCthulhu,
                                "the original server boss update reached the companion's independent world observation");
                        }
                        finally { Call(host, "LeaveNpcObservation", primaryNpcs); }
                        body.KillMe(PlayerDeathReason.ByCustomReason("隔离验证原版世界箱迟到确认"), 999, 0);
                        nativeDuration = body.respawnTimer;
                        Require(body.dead && nativeDuration > 300 && !body.AllowsRespawnTimerSkip() &&
                            (long)Get(actor, "Generation") != originalActivation && Snapshot(deathPull.id).State == "cancelled",
                            "actual softcore death renews the body, with native revival later than the ordinary receipt deadline");
                        closesBeforeRevival = sent.Count(packet => packet[2] == 33);
                        if (closesBeforeRevival == 1)
                        {
                            capturePrimaryClose = true;
                            CloseBox();
                            leaseClose = contents.Single(packet => packet[2] == 80);
                        }
                        for (; waited < nativeDuration + 30 && body.dead; waited++)
                        {
                            NativeQuickItemChecks.BeginWorldStep();
                            body.Update(body.whoAmI);
                            Call(host, "PumpTaskChestReceipts");
                        }
                    }
                    finally
                    {
                        capturePrimaryClose = false;
                        try
                        {
                            boss.life = 0;
                            boss.active = false;
                            ReceiveBossObservation();
                        }
                        finally
                        {
                            Client();
                            Main.npc[bossSlot] = previousBoss;
                        }
                    }
                    Console.WriteLine($"FOLLOWUP CHEST timer={nativeDuration} waited={waited} dead={body.dead} remaining={body.respawnTimer} " +
                        $"sameBody={ReferenceEquals(Get(actor, "Body"), originalBody)} sameConnection={ReferenceEquals(Get(actor, "Connection"), connection)} " +
                        $"stones={Count(ItemID.StoneBlock)} fault={Get(actor, "Faulted")} oldClose={closesBeforeRevival}");
                    Require(!body.dead && ReferenceEquals(Get(actor, "Body"), originalBody) &&
                        ReferenceEquals(Get(actor, "Connection"), connection) && waited > 300 && Count(ItemID.StoneBlock) == 0,
                        "revived original body has no inventory credit before the actual receipt");
                    identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                        (long)Get(actor, "Generation"), profile.DataEpoch);
                    var newBodyTask = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "复活后独立待命",
                        new[] { new CompanionTaskStep("stand_by", null) }, Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                    PumpBox();
                    var newControl = Get(actor, "TaskControlId");
                    var oldDestination = chest.item[1];
                    var originalPrimary = Netplay.Connection.Socket;
                    try
                    {
                        Netplay.Connection.Socket = new TcpSocket(assistant);
                        Decode(NetMessage.buffer[256], delayedReceipt);
                        Require(Count(ItemID.StoneBlock) == 0 && Snapshot(deathPull.id).Attempts.Single().Completed == 0,
                            "an otherwise matching frame from another primary socket cannot receive the original debit");
                    }
                    finally { Netplay.Connection.Socket = originalPrimary; chest.item[1] = oldDestination; }
                    Decode(NetMessage.buffer[256], delayedReceipt);
                    if (leaseClose != null) Decode(NetMessage.buffer[256], leaseClose);
                    Decode(NetMessage.buffer[256], delayedReceipt);
                    var afterDeath = Snapshot(deathPull.id);
                    Require(afterDeath.State == "cancelled" && afterDeath.Attempts.Single().Completed == 1 &&
                        Count(ItemID.StoneBlock) == 1 && chest.item[1].stack == serverCount &&
                        Equals(Get(actor, "TaskControlId"), newControl) && Snapshot(newBodyTask.TaskId).State == "succeeded" &&
                        sent.Count(packet => packet[2] == 32) == 1 && sent.Count(packet => packet[2] == 33) == closesBeforeRevival,
                        "the real same-connection late receipt conserves one item, credits only the retired attempt and leaves the new command alone");
                    Require(closesBeforeRevival == 1 && leaseClose != null, "the original open lease closes before revival exactly once");
                    body.inventory.First(item => item.type == ItemID.StoneBlock).TurnToAir();
                    chest.item[1].stack = 6;
                    Console.WriteLine($"PASS native server chest debit=1, original revival={waited}/{nativeDuration}, " +
                        $"primary 32 then original 80, receipt=1, foreign socket=0, duplicate=0, new task unchanged.");

                    VerifiedChest();
                    sourceReport = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "resource_sources",
                        new Dictionary<string, object> { ["item_type"] = (int)ItemID.StoneBlock }, anchor);
                    Require(sourceReport.Value?.StartsWith("chest:", StringComparison.Ordinal) == true && sourceReport.Completed == 6,
                        "the new activation observes the same real chest afresh; it cannot reuse the retired activation's source token");
                    var eofPull = WriteBox(deposit: false);
                    Require(ConsumeBox(eofPull.frame) == 5 && contents.Count == 1 && Count(ItemID.StoneBlock) == 0,
                        "the server really debited the second chest slot before its primary result is delivered");
                    byte[] primaryReceipt = contents[0];
                    Call(connection, "Disconnect", "测试队友流结束而真人主流仍连接");
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "Update", 0UL);
                    Require(!(bool)Get(actor, "Closing") && !(bool)Get(actor, "RecallAfterItemReceipt") &&
                        (bool)Call(host, "TaskChestCanStillReply", actor) && Count(ItemID.StoneBlock) == 0 && sent.Count(p => p[2] == 32) == 1,
                        "normal Update after actor-only EOF retains the exact primary receipt lease without a Recall command, credit or reissue");
                    long beforeCredit = ((CompanionProfile)Get(actor, "Profile")).Revision;
                    Decode(NetMessage.buffer[256], primaryReceipt);
                    Decode(NetMessage.buffer[256], primaryReceipt);
                    Require(((CompanionProfile)Get(actor, "Profile")).Revision == beforeCredit + 1 &&
                        Snapshot(eofPull.id).State == "succeeded" && chest.item[1].stack == 5 && Count(ItemID.StoneBlock) == 1,
                        "the original primary receipt commits and captures one credit even if its bytes are presented again");
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "Update", 0UL);
                    Require((bool)Get(actor, "CloseCaptured"), "ordinary EOF retirement captures the final body after its primary-stream settlement");
                    var savedEof = (CompanionProfile)Get(actor, "Profile");
                    WaitForArchive(profiles, savedEof);
                    VerifyArchiveReopen(profiles, savedEof, reopened => Require(
                        reopened.inventory.Where(item => item.type == ItemID.StoneBlock).Sum(item => item.stack) == 1,
                        "the same actor reopens with the single confirmed chest credit"));
                    return;
                }

                void VerifyRecallCraft(string name, bool? approval, bool endWithBufferedDenial = false, bool primaryOffBeforeEof = false)
                {
                    // A real close retires its body. Use an isolated roster member
                    // so the existing resource and softcore-death fixtures stay intact.
                    Main.netMode = 0;
                    Require((bool)Call(host, "Create", name), "create an isolated crafting recall body");
                    CompanionProfile entry = null;
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(profiles, "Pump");
                        entry = ((IEnumerable<CompanionProfile>)Get(profiles, "Profiles")).SingleOrDefault(candidate => candidate.Name == name);
                        return entry != null && (bool)Call(profiles, "IsSaved", entry.Id);
                    });
                    Require((bool)Call(host, "Join", entry.Id), "join the isolated crafting recall body");
                    var actorBody = (Player)Call(host, "GetBody", entry.Id);
                    var recalling = Call(host, "Owned", actorBody);
                    actorBody.Bottom = body.Bottom;
                    actorBody.releaseUseItem = true;
                    actorBody.inventory[5] = new Item(ItemID.Wood) { stack = 2 };
                    int role = actorBody.whoAmI;
                    var previousRole = Netplay.Clients[role];
                    var outgoing = new List<byte[]>();
                    using (var actorWire = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                        new object[] { new Action<byte[]>(outgoing.Add), new Action(() => { }) }, null))
                    {
                        try
                        {
                            Set(recalling, "Connection", actorWire);
                            Netplay.Clients[role] = Program.CreateRemoteClient(role, 10, new TcpSocket(serverAssistant));
                            chest.item[0] = new Item(ItemID.Gel) { stack = 3 };
                            VerifiedChest();
                            // The preceding buffered EOF case pumped Host.Update
                            // after switching to a detached multiplayer socket.
                            // The isolated case must await *that* world's rules,
                            // just as normal updates would, without advancing
                            // the assertion-sensitive connection drains below.
                            var zones = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true);
                            var pump = AccessTools.Method(zones, "Pump");
                            var root = Get(host, "zoneGameDirectory");
                            NativeQuickItemChecks.Until(() =>
                            {
                                pump.Invoke(null, new[] { root });
                                return (bool)AccessTools.Property(zones, "CanEdit").GetValue(null);
                            });
                            Require((bool)Call(host, "CraftSourceCurrent", recalling, chest, true),
                                "the real synced unlocked source is admitted under the current world's interaction rules");
                            var who = new CompanionTaskIdentity(entry.OwnerId, entry.Id, (long)Get(host, "session"),
                                (long)Get(recalling, "Generation"), entry.DataEpoch);
                            var step = new CompanionTaskStep("craft_item", new Dictionary<string, object> { ["item_type"] = (int)ItemID.Torch,
                                ["amount"] = 6, ["allow_nearby"] = true });
                            var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", who, "制作中收回", new[] { step }, anchor, Guid.NewGuid());
                            var frame = Issue(recalling, outgoing);
                            if (approval.HasValue)
                            {
                                if (!approval.Value) chest.item[0] = new Item();
                                Server();
                                Main.player[role] = new Player { whoAmI = role, active = true };
                                byte[] reply;
                                try
                                {
                                    Decode(NetMessage.buffer[role], frame);
                                    reply = ReadFrame(assistant.GetStream());
                                    Require(CraftFrame(reply) && (reply[5] == 1) == approval.Value, "original server chose the expected bool");
                                }
                                finally { Main.player[role] = actorBody; Client(); }
                                if (endWithBufferedDenial) QueueOrdinaryFrames(actorWire, 96);
                                Call(actorWire, "ReceiveRelay", reply);
                            }
                            if (endWithBufferedDenial)
                            {
                                // The fixture attaches the actual body locally.
                                // Model its completed slot fence and deliver
                                // the original primary on before either end.
                                Set(recalling, "PrimarySlotConfirmed", true);
                                Set(recalling, "BirthSubmitted", true);
                                Decode(NetMessage.buffer[256], new byte[] { 5, 0, 14, (byte)role, 1 });
                                Require((bool)Get(recalling, "PrimarySlotSawJoin"), "the primary observed this exact installed role's original on");
                                if (!primaryOffBeforeEof) Call(actorWire, "Disconnect", "测试已接收回执后的断线");
                                Require((bool)Get(actorWire, "Finished") == !primaryOffBeforeEof, "fix the two stream-end orders independently");
                                Decode(NetMessage.buffer[256], new byte[] { 5, 0, 14, (byte)role, 0 });
                                Require(actorBody.active && !(bool)Get(recalling, "Closing"),
                                    "primary off for this exact slot (no replacement join) must not discard the old relay's received denial");
                                if (primaryOffBeforeEof)
                                {
                                    Require((bool)Get(actorWire, "Finished") && !(bool)Get(actorWire, "FinishedAndDrained") &&
                                        !(bool)Call(actorWire, "TrySend", new byte[] { 3, 0, 154 }),
                                        "primary off seals new work without waiting for the actor relay's own EOF");
                                    // If admitted, these valid later frames
                                    // would keep the role past the second pump.
                                    QueueOrdinaryFrames(actorWire, 96);
                                }
                            }
                            bool testHands = approval == true;
                            if (testHands)
                            {
                                actorBody.statLife = 15;
                                actorBody.statLifeMax = actorBody.statLifeMax2 = 100;
                                actorBody.inventory[18] = new Item(ItemID.LesserHealingPotion) { stack = 2 };
                                actorBody.inventory[19] = new Item(ItemID.LifeCrystal);
                                Require((bool)Call(host, "SupplyActorReady", recalling) && actorBody.potionDelay == 0,
                                    "this live, wounded actor had a usable recovery opportunity before recall");
                            }
                            if (primaryOffBeforeEof)
                                Require(!(bool)Get(recalling, "RecallAfterItemReceipt") && actorBody.inventory[5].stack == 1,
                                    "the primary off alone leaves the original debit for the old receipt consumer");
                            else Require((bool)Call(host, "Recall", entry.Id) && !(bool)Get(recalling, "Closing") &&
                                (bool)Call(host, "RecallPending", entry.Id) && actorBody.inventory[5].stack == 1,
                                "the public recall leaves the original body and its debit available to the receipt consumer");
                            NativeQuickItemChecks.BeginWorldStep();
                            if (testHands)
                            {
                                int before = outgoing.Count;
                                actorBody.Update(role);
                                Require(Equals(Get(recalling, "LastUpdate"), Main.GameUpdateCount) &&
                                    actorBody.inventory[18].stack == 2 && actorBody.potionDelay == 0,
                                    "the actual wounded body update admits no additional automatic potion while awaiting the craft");
                                actorBody.selectedItemState.Select(19);
                                actorBody.releaseUseItem = actorBody.controlUseItem = true;
                                actorBody.ItemCheck();
                                Require(actorBody.inventory[19].type == ItemID.LifeCrystal && actorBody.statLifeMax == 100 &&
                                    !outgoing.Skip(before).Any(packet => packet[2] == 5 || packet[2] == 13 || packet[2] == 16 || packet[2] == 17 || packet[2] == 79),
                                    "an unsubmitted direct native ItemCheck cannot start or publish a new inventory or world action during the drain");
                            }
                            if (!approval.HasValue)
                            {
                                Call(host, "PumpConnection", recalling);
                                Require(!(bool)Get(recalling, "Closing"), "recall waits while the live connection may still confirm");
                                for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                            }
                            if (endWithBufferedDenial)
                            {
                                Call(host, "Update", 0UL);
                                Require(!(bool)Get(recalling, "Closing") && !(bool)Get(actorWire, "FinishedAndDrained") && actorBody.inventory[5].stack == 1,
                                    "one normal host update at EOF handles only 96 preceding frames and keeps the original denial owner");
                                NativeQuickItemChecks.BeginWorldStep();
                                Call(host, "Update", 0UL);
                            }
                            else Call(host, "PumpConnection", recalling);
                            var result = (CompanionTaskSnapshot)Call(host, "GetTask", entry.OwnerId, entry.Id, task.TaskId);
                            var final = (CompanionProfile)Get(recalling, "Profile");
                            int expectedWood = approval == false ? 2 : 1, expectedTorch = approval == true ? 3 : 0;
                            Require((bool)Get(recalling, "CloseCaptured") && outgoing.Count(CraftFrame) == 1 &&
                                result.State == (approval == true ? "partial" : approval == false ? "failed" : "unconfirmed") &&
                                final.CraftResultUnconfirmed == !approval.HasValue && ReferenceEquals(oldCursor, Main.mouseItem),
                                "recall settles the submitted batch once, with no fresh craft and no false success: " + result.Detail);
                            WaitForArchive(profiles, final);
                            VerifyArchiveReopen(profiles, final, reopened => Require(
                                reopened.inventory.Where(item => item.type == ItemID.Wood).Sum(item => item.stack) == expectedWood &&
                                reopened.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack) == expectedTorch,
                                "the reopened body has only the real grant, explicit native refund, or unconfirmed debit"),
                                checkBackup: !approval.HasValue);
                            Call(host, "Release", recalling, true);
                        }
                        finally { Netplay.Clients[role] = previousRole; Client(); }
                    }
                }
                VerifyRecallCraft("制作收回批准", true);
                VerifyRecallCraft("制作收回拒绝", false, endWithBufferedDenial: true);
                VerifyRecallCraft("制作收回超时", null);
                Console.WriteLine("PASS crafting recall: native approval, denial buffered at EOF, and expired debit retained after archive reopen.");
                VerifyRecallCraft("制作主流先离开", false, endWithBufferedDenial: true, primaryOffBeforeEof: true);
                Console.WriteLine("PASS primary off before actor EOF: frame 97 settles the original craft exactly once without admitting later bytes.");

                var lostPull = WriteBox(deposit: false, ambiguous: rejectedPull.frame);
                // The actor transport retires before the queued frame reaches
                // the server. The still-connected primary has no 32 to decode.
                Call(connection, "Disconnect", "测试在服务器消费前中断队友连接");
                Call(host, "RetireTaskChestConnection", actor);
                Require(Snapshot(lostPull.id).State == "unconfirmed" && Count(ItemID.StoneBlock) == 0 && chest.item[1].stack == 6 &&
                    sent.Count(packet => packet[2] == 32) == 1,
                    "retirement before server consumption preserves both item counts without replay");
                for (int i = 0; i < 301; i++) NativeQuickItemChecks.BeginWorldStep();
                Call(host, "PumpTaskChestReceipts");
                Require(Count(ItemID.StoneBlock) == 0 && !body.inventoryChestStack.Any(held => held),
                    "only the uncredited withdrawal reservation ends on bounded receipt timeout");
                Console.WriteLine("PASS true Terraria chest 31/32 success, pre-receipt backpack unchanged, cancelled late receipt once, and ignored/disconnected transfer conserved.");
            }
            finally
            {
                wire.UnpatchAll(wire.Id);
                contents = null;
                actorReplies = null;
                Set(actor, "Connection", null);
                Call(connection, "Dispose");
                Main.netMode = oldMode;
                Main.dedServ = oldDedServ;
                Main.myPlayer = oldPlayer;
                if (!quitCase.HasValue) Main.player[body.whoAmI] = body;
                Main.sectionManager = oldSections;
                NetMessage.buffer = oldBuffers;
                Netplay.Clients = oldClients;
                Netplay.Connection.Socket = oldSocket;
                if (!quitCase.HasValue)
                {
                    Set(host, "ownerArchivePrimary", oldArchivePrimary);
                    Set(host, "ownerArchiveSocket", oldArchiveSocket);
                }
                Netplay.Connection.PendingTermination = oldTerminating;
                Netplay.Connection.State = oldState;
                chest.item[0] = oldChestGel;
                Array.Copy(oldInventory, body.inventory, oldInventory.Length);
                primary?.Dispose(); serverPrimary?.Dispose(); assistant?.Dispose(); serverAssistant?.Dispose();
                listener.Stop();
            }
        }

        internal static void QueueOrdinaryFrames(object connection, int count)
        {
            // A regular original Angler-quest notification has a three-byte
            // body. Only the transport fixture repeats it to fill one drain.
            var frame = new byte[] { 5, 0, MessageID.AnglerQuest, (byte)Main.anglerQuest, 0 };
            for (int i = 0; i < count; i++) Call(connection, "ReceiveRelay", frame);
        }

        internal static void WaitForArchive(object profiles, CompanionProfile expected) => NativeQuickItemChecks.Until(() =>
        {
            Call(profiles, "Pump");
            return (bool)Call(profiles, "IsRevisionSaved", expected);
        });

        internal static void VerifyArchiveReopen(object profiles, CompanionProfile expected, Action<Player> verifyBody,
            bool checkBackup = false, string reopenRoot = null)
        {
            var manager = Get(profiles, "manager");
            string sourceRoot = (string)Get(Get(manager, "archive"), "root");
            string sandbox = Terraria.Program.SavePath;
            Require(String.Equals(Path.GetFullPath(sourceRoot), Path.Combine(sandbox, "composition", "JueMingRData", "companions"),
                StringComparison.OrdinalIgnoreCase), "the wire fixture inspects only its exact temporary composition archive");
            // Only the copy uses the short temp root: the real current file
            // must still come from this probe's verified composition archive.
            string temp = Path.Combine(reopenRoot ?? Path.GetTempPath(), "JMR-cr-" + Guid.NewGuid().ToString("N"));
            try
            {
                string root = Path.Combine(temp, "JueMingRData", "companions");
                string character = Path.Combine("characters", expected.OwnerId.ToString("N"), expected.Id.ToString("N") + ".bin");
                string copy = Path.Combine(root, character);
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                // The roster discovers this single physical owner/profile
                // copy without depending on the active human or alias files.
                File.Copy(Path.Combine(sourceRoot, character), copy);
                byte[] oldBackup = null;
                if (checkBackup)
                {
                    File.Copy(Path.Combine(sourceRoot, character + ".bak"), copy + ".bak");
                    oldBackup = File.ReadAllBytes(copy + ".bak");
                }
                using (var reopened = new FileCompanionArchive(temp))
                {
                    var roster = reopened.LoadShared();
                    var profile = roster.Profiles.Single();
                    Require(roster.Error == null && profile.Id == expected.Id && profile.OwnerId == expected.OwnerId &&
                        profile.Revision == expected.Revision && profile.DataEpoch == expected.DataEpoch &&
                        profile.FishingDepositUnconfirmedSlots == expected.FishingDepositUnconfirmedSlots &&
                        profile.CraftResultUnconfirmed == expected.CraftResultUnconfirmed,
                        "a fresh archive opens the exact saved identity and operation evidence, not another revision");
                    verifyBody((Player)Call(profiles, "LoadBody", profile));
                }
                if (!checkBackup) return;
                File.Delete(copy);
                using (var reopened = new FileCompanionArchive(temp))
                {
                    var protectedRoster = reopened.LoadShared();
                    Require(protectedRoster.Profiles.Count == 0 && protectedRoster.Error != null && !File.Exists(copy) &&
                        File.ReadAllBytes(copy + ".bak").SequenceEqual(oldBackup),
                        "a missing current body preserves but does not automatically activate or rewrite its older backup");
                }
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        }

        private static bool CaptureChest(byte[] data, int remoteClient)
        {
            if (capturePrimaryPing && Main.netMode == 1 && remoteClient == 256 && data[2] == 154)
            {
                contents.Add(data.Take(BitConverter.ToUInt16(data, 0)).ToArray());
                return false;
            }
            if (Main.netMode != 2) return true;
            if (remoteClient == primaryRecipient && (data[2] == 32 || data[2] == 154 || data[2] == 155 || capturePrimaryClose && data[2] == 80 ||
                data[2] == MessageID.SyncNPC && data[3] == captureBossSlot))
            {
                contents.Add(data.Take(BitConverter.ToUInt16(data, 0)).ToArray());
                return false;
            }
            if (remoteClient == actorRecipient && (data[2] == 154 || data[2] == 32 || data[2] == 33 || data[2] == 155))
            {
                actorReplies.Add(data.Take(BitConverter.ToUInt16(data, 0)).ToArray());
                return false;
            }
            return true;
        }

        private static byte[] ReadFrame(NetworkStream stream)
        {
            using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                int size = reader.ReadUInt16();
                var frame = new byte[size];
                frame[0] = (byte)size;
                frame[1] = (byte)(size >> 8);
                byte[] payload = reader.ReadBytes(size - 2);
                Buffer.BlockCopy(payload, 0, frame, 2, payload.Length);
                return frame;
            }
        }

        private static void Decode(MessageBuffer decoder, byte[] frame)
        {
            Buffer.BlockCopy(frame, 2, decoder.readBuffer, 0, frame.Length - 2);
            decoder.ResetReader();
            decoder.GetData(0, frame.Length - 2, out _);
        }
    }
}
