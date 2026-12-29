using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using JueMingR.Testing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Net.Sockets;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionWormholeChecks
    {
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int PotionSlot = 44;
        private static int rejectKind;
        private static Player interruptedLocalBody;

        private static bool SkipCosmetic() => false;
        private static bool SkipLocalTeleport(Player __instance, int Style) =>
            Style != 3 || !ReferenceEquals(__instance, interruptedLocalBody);
        private static void InterruptLocalTeleport(Player player)
        {
            if (ReferenceEquals(player, interruptedLocalBody)) throw new IOException("fixture interruption before original position write");
        }
        private static bool RefuseOneNativeFrame(byte[] packet, ref bool __result)
        {
            if (packet[2] != rejectKind) return true;
            rejectKind = 0;
            __result = false;
            return false;
        }

        internal static void Run(object context)
        {
            NativeCombatAimChecks.Initialize();
            var outlets = new Harmony("JueMingR.Tests.QuickItemOutlets");
            outlets.Unpatch(AccessTools.Method(typeof(Player), "Spawn"), HarmonyPatchType.Prefix, outlets.Id);
            var cosmetics = new Harmony("JueMingR.Tests.WormholeCosmetics");
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                cosmetics.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeCompanionWormholeChecks), nameof(SkipCosmetic)));
            var host = Get(context, "Companions");
            try
            {
                Main.spawnTileX = 60; Main.spawnTileY = 58;
                Main.leftWorld = Main.topWorld = 0;
                Main.rightWorld = Main.maxTilesX * 16; Main.bottomWorld = Main.maxTilesY * 16;
                Main.maxSectionsX = Math.Max(1, Main.maxTilesX / 200);
                Main.maxSectionsY = Math.Max(1, Main.maxTilesY / 150);
                NativeCompanionCoreLifecycleChecks.PrepareHuman();
                var human = Main.LocalPlayer;
                var profiles = Get(host, "profiles");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
                Require((bool)Call(host, "Create", "虫洞验证甲") && (bool)Call(host, "Create", "虫洞验证乙"), "two real recall profiles created");
                CompanionProfile[] roster = null;
                NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "Update", 0UL);
                    roster = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().ToArray();
                    return roster.Length == 2 && roster.All(p => (bool)Call(profiles, "IsSaved", p.Id));
                });
                Guid first = roster.Single(p => p.Name == "虫洞验证甲").Id;
                Guid second = roster.Single(p => p.Name == "虫洞验证乙").Id;
                Require((bool)Call(host, "Join", first) && (bool)Call(host, "Join", second), "real native bodies are ready");
                var body = (Player)Call(host, "GetBody", first);
                var other = (Player)Call(host, "GetBody", second);
                var actor = Call(host, "Owned", body);
                var feedback = new List<(Guid Id, string Text, bool Result)>();
                Set(host, "ManualRecallFeedback", new Action<Guid, string, bool>((id, text, ok) => feedback.Add((id, text, ok))));
                // The wire scene supplies fresh positions and inventory. A
                // local assertion can report its first failure without hiding
                // a separate pre-write transport regression in the same run.
                var failed = new List<BusinessAssertionException>();
                try { Local(host, actor, first, second, human, body, other, feedback); }
                catch (BusinessAssertionException error) { failed.Add(error); }
                try { NativeCompanionAutoTeleportChecks.Run(host, first, second, human, body, other); }
                catch (BusinessAssertionException error) { failed.Add(error); }
                try { Wire(host, actor, first, human, body, feedback); }
                catch (BusinessAssertionException error) { failed.Add(error); }
                if (failed.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed[0]).Throw();
                if (failed.Count != 0) throw new BusinessAssertionException(String.Join(Environment.NewLine, failed));
            }
            finally
            {
                Call(host, "OnSessionEnded");
                cosmetics.UnpatchAll(cosmetics.Id);
            }
        }

        private static void Local(object host, object actor, Guid first, Guid second, Player human, Player body, Player other,
            List<(Guid Id, string Text, bool Result)> feedback)
        {
            var oldCamera = Main.screenPosition;
            human.position = new Vector2(960, 820); body.position = new Vector2(510, 820); other.position = new Vector2(380, 820);
            body.team = 2; human.team = 4;
            Put(body.inventory, PotionSlot, 2); Put(human.inventory, PotionSlot, 1);
            var aiPotion = body.inventory[PotionSlot];
            var ownerPotion = human.inventory[PotionSlot];
            var start = body.position;
            int visits = PaymentVisits(host);
            Require((bool)Call(host, "SetBehavior", first, new CompanionBehavior { Follow = false }), "the actual AI starts with Follow off");
            var mobility = Get(actor, "Mobility");
            object previous = Get(mobility, "PositionRevision");
            Set(mobility, "Result", Enum.Parse(Get(mobility, "Result").GetType(), "Started"));
            Set(mobility, "DoorNeedsClose", true);
            Require(Query(host, first, out _) && body.position == start && PaymentVisits(host) == visits && feedback.Count == 0,
                "ordinary availability neither scans payment slots nor moves the body");
            Require(Recall(host, first) && body.Bottom == human.Bottom && body.teleportStyle == 3 &&
                ReferenceEquals(body.inventory[PotionSlot], aiPotion) && aiPotion.stack == 2 &&
                ReferenceEquals(human.inventory[PotionSlot], ownerPotion) && ownerPotion.stack == 1 && PaymentVisits(host) == visits &&
                Main.screenPosition == oldCamera && human.team == 4 && body.team == 2,
                "singleplayer style 3 preserves both potion stacks, human camera and teams");
            var behavior = Get(actor, "Behavior");
            Vector2 anchor = (Vector2)Get(behavior, "anchor");
            var navigator = Get(behavior, "Navigator");
            Require((int)Get(mobility, "PositionRevision") == (int)previous + 1 && (string)Get(mobility, "Result").ToString() == "Idle" &&
                !(bool)Get(mobility, "DoorNeedsClose") && anchor == body.Center &&
                (long)Get(navigator, "pendingAction") == 0 && !(bool)Get(navigator, "ActionCommitted") &&
                (int)Get(Get(navigator, "program"), "Length") == 0 && !(bool)Get(navigator, "delivered") &&
                !(bool)Get(navigator, "TemporaryControl") && Get(navigator, "QueryStatus").ToString() == "Idle" &&
                !((CompanionProfile)Get(actor, "Profile")).Behavior.Follow,
                "real landing retires position action and reanchors the still-disabled Follow");
            Require(!Recall(host, first) && ReferenceEquals(body.inventory[PotionSlot], aiPotion) && aiPotion.stack == 2,
                "a second action targeting the same landing is still rejected");
            Require(feedback.Count == 2 && feedback[0].Result && feedback[0].Text == body.name + " · 已传送" &&
                !feedback[1].Result && feedback[1].Text == "队友已在目标位置。",
                "the backend emits one accurate action result per entry");

            body.position -= new Vector2(70, 0);
            body.inventory[PotionSlot] = new Item(); human.inventory[PotionSlot] = new Item(); Put(body.bank4.item, 0, 2);
            Require(Query(host, second, out _) && Recall(host, second) && other.Bottom == human.Bottom && human.inventory[PotionSlot].IsAir,
                "another AI lands with no potion in either main backpack");
            object[] paidQuery = { first, null };
            Require(Query(host, first, out _) && !(bool)Call(host, "QueryPaidRecall", paidQuery) &&
                (string)paidQuery[1] == "需要消耗虫洞药水" && body.bank4.item[0].stack == 2,
                "ordinary admission ignores supplies but the explicit paid path still rejects a void-bag-only potion");
            human.dead = true;
            Put(body.inventory, PotionSlot, 1);
            Require(!Recall(host, first) && body.inventory[PotionSlot].stack == 1 && feedback.Last().Text == "需要存活的当前玩家。",
                "a dead target still prevents ordinary recall");
            human.dead = false;
            var position = body.position;
            var pot = body.inventory[PotionSlot];
            int localRevision = (int)Get(mobility, "PositionRevision");
            body.environmentBuffImmunityTimer = 0;
            body.shimmering = body.shimmerWet = body.wet = true;
            interruptedLocalBody = body;
            var patch = new Harmony("JueMingR.Tests.WormholeLocalBoundary");
            try
            {
                var teleport = AccessTools.Method(typeof(Player), nameof(Player.Teleport));
                patch.Patch(teleport, prefix: new HarmonyMethod(typeof(NativeCompanionWormholeChecks), nameof(SkipLocalTeleport)) { priority = Priority.First });
                int paidVisits = PaymentVisits(host);
                Require(!Recall(host, first) && body.position == position && ReferenceEquals(body.inventory[PotionSlot], pot) && pot.stack == 1 &&
                    PaymentVisits(host) == paidVisits && body.environmentBuffImmunityTimer == 0 && body.shimmering &&
                    feedback.Last().Text == "未能提交传送。" && !feedback.Last().Result,
                    "a skipped native body is not submitted and ordinary recall does not even look for payment");
                Require(!PaidRecall(host, first) && body.position == position && ReferenceEquals(body.inventory[PotionSlot], pot) && pot.stack == 1 &&
                    (GetOptional(host, "WormholePaymentInventoryVisits") == null || PaymentVisits(host) > paidVisits) &&
                    body.environmentBuffImmunityTimer == 0 && body.shimmering && feedback.Last().Text == "未能提交传送。",
                    "the same skip on an explicitly paid request restores the exact provisional potion");
                patch.Unpatch(teleport, HarmonyPatchType.Prefix, patch.Id);
                patch.Patch(AccessTools.Method(typeof(Terraria.GameContent.PressurePlateHelper), "UpdatePlayerPosition"),
                    prefix: new HarmonyMethod(typeof(NativeCompanionWormholeChecks), nameof(InterruptLocalTeleport)));
                Require(Recall(host, first) && body.position == position && ReferenceEquals(body.inventory[PotionSlot], pot) && pot.stack == 1 &&
                    body.environmentBuffImmunityTimer == 4 && !body.shimmering && !body.shimmerWet && !body.wet &&
                    (int)Get(mobility, "PositionRevision") == localRevision && (uint)Get(actor, "AutoTeleportDelay") == 900 &&
                    feedback.Last().Text == "传送结果未确认。" && !feedback.Last().Result,
                    "an entered local call keeps native side effects and long backoff but reports unconfirmed with no move or debit");
                body.environmentBuffImmunityTimer = 0;
                body.shimmering = body.shimmerWet = body.wet = true;
                Require(PaidRecall(host, first) && body.position == position && body.inventory[PotionSlot].IsAir &&
                    body.environmentBuffImmunityTimer == 4 && !body.shimmering && !body.shimmerWet && !body.wet &&
                    (int)Get(mobility, "PositionRevision") == localRevision && feedback.Last().Text == "传送结果未确认，已消耗 1 瓶虫洞药水。",
                    "the same entered local failure on the paid path retains its debit and reports it as unconfirmed");
            }
            finally { interruptedLocalBody = null; patch.UnpatchAll(patch.Id); }
            Console.WriteLine("PASS local original style 3 without payment, dead-owner and duplicate rejection, standby anchor and actual motion state.");
            Console.WriteLine("PASS original SP skip versus entered failure, including exact refund and retained debit on the explicitly paid path.");
        }

        private static void TransportBoundary(object host, object actor, Guid id, Player body, Type connectionType,
            List<(Guid Id, string Text, bool Result)> feedback)
        {
            var original = Get(actor, "Connection");
            var position = body.position;
            var potion = body.inventory[PotionSlot];
            // Keep the TCP worker unstarted so the real production queue
            // stays at its physical capacity boundary deterministically.
            using (var blocked = (IDisposable)Activator.CreateInstance(connectionType, Fields, null, new object[] { "127.0.0.1", 1 }, null))
            try
            {
                Set(actor, "Connection", blocked);
                for (int remaining = 4 * 1024 * 1024 - 8; remaining > 0;)
                {
                    int size = Math.Min(remaining, ushort.MaxValue);
                    var frame = new byte[size]; frame[0] = (byte)size; frame[1] = (byte)(size >> 8); frame[2] = 10;
                    Require((bool)Call(blocked, "TrySend", frame), "fill real direct TCP queue through native-format framed admission");
                    remaining -= size;
                }
                bool accepted = PaidRecall(host, id);
                Require(!accepted && ReferenceEquals(body.inventory[PotionSlot], potion) && potion.stack == 2 && body.position == position &&
                    (long)Get(blocked, "sentPings") == 2 && (int)Get(blocked, "outgoingBytes") == 4 * 1024 * 1024 - 2 &&
                    feedback.Last().Text == "未能提交传送。" && !feedback.Last().Result,
                    "real capacity accepts both fences but rejects the paid native mode 2 before enqueue and restores its exact source; " +
                    "accepted=" + accepted + ", count=" + body.inventory[PotionSlot].stack + ", bytes=" + Get(blocked, "outgoingBytes") +
                    ", result=" + feedback.Last().Text);
            }
            finally
            {
                Call(host, "RetireWormholes", actor);
                ((Queue<long>)Get(Get(actor, "WorldSource"), "Pings")).Clear();
                Set(actor, "Connection", original);
            }

            foreach (bool paid in new[] { false, true })
            {
                var relayed = new List<byte[]>();
                Action<byte[]> forward = frame =>
                {
                    relayed.Add(frame);
                    if (frame[2] == 65) throw new IOException("fixture failure after handing mode 2 to the relay");
                };
                using (var relay = (IDisposable)Activator.CreateInstance(connectionType, Fields, null, new object[] { forward, (Action)(() => { }) }, null))
                try
                {
                    Set(actor, "Connection", relay);
                    bool submitted = paid ? PaidRecall(host, id) : Recall(host, id);
                    var window = ((IList)((IDictionary)Get(host, "wormholeWindows"))[actor])[0];
                    Require(submitted && Get(window, "Send").ToString() == "Uncertain" && body.position == position &&
                        relayed.Select(frame => frame[2]).Take(3).SequenceEqual(new byte[] { 154, 65, 154 }) &&
                        feedback.Last().Text == "正在等待传送结果。",
                        "an exception after the relay sees mode 2 is uncertain, not a rejected or completed move");
                    Require(paid ? body.inventory[PotionSlot].stack == potion.stack - 1 :
                        ReferenceEquals(body.inventory[PotionSlot], potion) && potion.stack == 2 && relayed.Count == 3,
                        "an uncertain paid request retains its debit; the ordinary request emits no inventory frame");
                }
                finally
                {
                    Call(host, "RetireWormholes", actor);
                    ((Queue<long>)Get(Get(actor, "WorldSource"), "Pings")).Clear();
                    Set(actor, "Connection", original);
                    body.inventory[PotionSlot] = potion;
                }
            }
            Console.WriteLine("PASS actual TCP pre-write refund on the paid path; uncertain relay submission stays distinct from arrival and payment.");
        }

        private static void Wire(object host, object actor, Guid id, Player human, Player body,
            List<(Guid Id, string Text, bool Result)> feedback)
        {
            var clientPlayers = Main.player;
            var clients = Netplay.Clients;
            var buffers = NetMessage.buffer;
            var socket = Netplay.Connection.Socket;
            var sections = Main.sectionManager;
            int clientState = Netplay.Connection.State, oldMode = Main.netMode, clientIndex = Main.myPlayer;
            bool dedicated = Main.dedServ;
            var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var outlets = new Harmony("JueMingR.Tests.QuickItemOutlets");
            outlets.Unpatch(AccessTools.Method(typeof(NetMessage), "SendPacket"), HarmonyPatchType.Prefix, outlets.Id);
            try
            {
                if (Convert.ToInt32(Get(Terraria.Net.NetManager.Instance, "_moduleCount")) == 0)
                    Terraria.Initializers.NetworkInitializer.Load();
                using (var ownerWire = new WirePair())
                using (var remoteWire = new WirePair())
                using (var connection = (IDisposable)Activator.CreateInstance(connectionType, Fields, null,
                    new object[] { IPAddress.Loopback.ToString(), ((IPEndPoint)listener.LocalEndpoint).Port }, null))
                {
                    Call(connection, "Start");
                    NativeQuickItemChecks.Until(listener.Pending);
                    using (var aiPeer = listener.AcceptTcpClient())
                    {
                        var stream = aiPeer.GetStream(); stream.ReadTimeout = 6000;
                        aiPeer.NoDelay = true;
                        int ai = body.whoAmI, player = human.whoAmI, observer = 249;
                        body.position = new Vector2(520, 820); human.position = new Vector2(960, 820);
                        var initial = body.position;
                        var dest = human.Bottom - new Vector2(body.width * .5f, body.height);
                        Put(body.inventory, PotionSlot, 2);
                        var serverPlayers = (Player[])clientPlayers.Clone();
                        var observerPlayers = (Player[])clientPlayers.Clone();
                        foreach (var table in new[] { serverPlayers, observerPlayers })
                        {
                            table[player] = Replica(human); table[ai] = Replica(body);
                            table[observer] = new Player { active = true, whoAmI = observer, position = new Vector2(600, 780), name = "Observer" };
                        }
                        Netplay.Clients = Enumerable.Range(0, 256).Select(index => new RemoteClient { Id = index }).ToArray();
                        NetMessage.buffer = Enumerable.Range(0, 257).Select(index => new MessageBuffer { whoAmI = index }).ToArray();
                        foreach (var endpoint in new[] { (player, ownerWire.Peer), (ai, aiPeer), (observer, remoteWire.Peer) })
                        {
                            Netplay.Clients[endpoint.Item1] = Program.CreateRemoteClient(endpoint.Item1, 10, new TcpSocket(endpoint.Item2));
                            Netplay.Clients[endpoint.Item1].TileSections[0, 0] = true;
                            NetMessage.buffer[endpoint.Item1].broadcast = true;
                        }
                        Main.sectionManager = new WorldSections(Main.maxSectionsX, Main.maxSectionsY);
                        Main.sectionManager.SetAllSectionsLoaded();
                        Netplay.Connection.State = 10; Netplay.Connection.Socket = new TcpSocket(ownerWire.Client);
                        Set(actor, "Connection", connection);
                        var camera = Main.screenPosition;
                        void Client(Player[] table, int index) { Main.netMode = 1; Main.dedServ = false; Main.player = table; Main.myPlayer = index; }
                        void Server() { Main.netMode = 2; Main.dedServ = true; Main.player = serverPlayers; Main.myPlayer = 255; }
                        Client(clientPlayers, clientIndex);
                        TransportBoundary(host, actor, id, body, connectionType, feedback);
                        feedback.Clear();
                        var reject = new Harmony("JueMingR.Tests.WormholeQueueRefusal");
                        reject.Patch(AccessTools.Method(connectionType, "TrySend"),
                            prefix: new HarmonyMethod(typeof(NativeCompanionWormholeChecks), nameof(RefuseOneNativeFrame)));
                        try
                        {
                            rejectKind = 65;
                            var potion = body.inventory[PotionSlot];
                            Require(!Recall(host, id) && ReferenceEquals(body.inventory[PotionSlot], potion) && potion.stack == 2 &&
                                body.position == initial && feedback.Last().Text == "未能提交传送。" && !feedback.Last().Result,
                                "a known mode-2 queue rejection never submits, moves or changes an inventory slot for ordinary recall");
                            var rejectedFirst = ReadFrame(stream); var rejectedLast = ReadFrame(stream);
                            Require(rejectedFirst[2] == 154 && rejectedLast[2] == 154, "a rejected native command leaves just its two original fences");
                            Server(); Apply(rejectedFirst, ai); Apply(rejectedLast, ai);
                            Client(clientPlayers, player);
                            NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return ((IDictionary)Get(host, "wormholeWindows")).Count == 0; });
                            rejectKind = 5;
                            var flow = Get(actor, "WorldSource");
                            Set(flow, "Requested", true);
                            Call(host, "FlushSource", actor);
                            Require(PaidRecall(host, id) && !PaidRecall(host, id) && body.position == initial && body.inventory[PotionSlot].stack == 1,
                                "explicit paid submission charges exactly once while authoritative local position waits");
                            Require(((IList)Get(host, "pendingItemSync")).Count == 1 && rejectKind == 0,
                                "a refusal at the actual AI inventory send leaves that exact slot pending");
                            Call(host, "FlushItemSync", true);
                            Require(((IList)Get(host, "pendingItemSync")).Count == 0,
                                "the later original accepted inventory send clears the pending slot without consuming again");
                        }
                        finally { rejectKind = 0; reject.UnpatchAll(reject.Id); }
                        var worldFence = ReadFrame(stream);
                        var begin = ReadFrame(stream); var request = ReadFrame(stream); var end = ReadFrame(stream); var debit = ReadFrame(stream);
                        Require(worldFence[2] == 154 && begin[2] == 154 && request[2] == 65 && request[3] == 2 && request[14] == 3 && end[2] == 154 &&
                            debit[2] == 5 && debit[3] == ai && BitConverter.ToInt16(debit, 4) == PotionSlot,
                            "the AI's actual TCP stream contains two original ordered 154s around original mode 2 and its own inventory frame");
                        Server();
                        foreach (var frame in new[] { worldFence, begin, request, end, debit }) Apply(frame, ai);
                        Require(serverPlayers[ai].position == dest && serverPlayers[player].position == human.position &&
                            serverPlayers[ai].inventory[PotionSlot].stack == 1, "original server applies mode 2 only to sender and independently applies its potion slot");
                        var primaryEcho = NativeCompanionTeamChecks.ReadKind(ownerWire.Client.GetStream(), 65);
                        var observed = NativeCompanionTeamChecks.ReadKind(remoteWire.Client.GetStream(), 65);
                        Client(clientPlayers, player); Apply(primaryEcho, 256);
                        Require(body.position == initial, "primary original broadcast does not apply the owned AI displacement twice");
                        NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return feedback.Any(entry => entry.Text.Contains("已传送")); });
                        Require((long)Get(Get(actor, "WorldSource"), "Completed") == 1, "the older native world-snapshot reply keeps its own FIFO marker");
                        Require(body.position == dest && body.teleportStyle == 3 && Main.screenPosition == camera, "original directed decoder moves only the secondary body and leaves the camera alone");
                        var ack = NativeCompanionTeamChecks.ReadKind(stream, 65);
                        Require(ack[3] == 3, "the secondary decoder itself emitted native mode 3");
                        Client(observerPlayers, observer); Apply(observed, 256);
                        Require(observerPlayers[ai].position == dest && observerPlayers[player].position == human.position,
                            "a separately connected observer's original decoder receives the actual AI teleport");
                        Server(); Apply(ack, ai);
                        Require((int)Get(serverPlayers[ai], "unacknowledgedTeleports") == 0, "original server consumes the genuine ACK and releases its position gate");

                        Client(clientPlayers, player);
                        human.position += new Vector2(144, 0);
                        var stalePotion = body.inventory[PotionSlot];
                        Require(Recall(host, id) && ReferenceEquals(body.inventory[PotionSlot], stalePotion) && stalePotion.stack == 1,
                            "the ordinary request enters flight without touching the remaining AI bottle");
                        begin = ReadFrame(stream); request = ReadFrame(stream); end = ReadFrame(stream);
                        Require(begin[2] == 154 && request[2] == 65 && request[3] == 2 && end[2] == 154,
                            "ordinary recall has its own original ordered submission window");
                        long oldGeneration = (long)Get(actor, "Generation");
                        body.KillMe(PlayerDeathReason.ByCustomReason("isolated recall-generation death"), 999, 0);
                        Require(body.dead && (long)Get(actor, "Generation") != oldGeneration && ReferenceEquals(Get(actor, "Connection"), connection),
                            "real ordinary death renews the activation while retaining body and secondary TCP connection");
                        body.respawnTimer = 0;
                        Call(host, "AfterBody", actor);
                        Require(!body.dead, "actual native after-body consumer revives the retained body before old responses");
                        var respawn = body.position;
                        int completed = feedback.Count(entry => entry.Text.Contains("已传送"));
                        Server();
                        foreach (var frame in new[] { begin, request, end }) Apply(frame, ai);
                        Client(clientPlayers, player);
                        NativeQuickItemChecks.Until(() =>
                        {
                            Call(host, "PumpConnection", actor);
                            return ((IDictionary)Get(host, "wormholeWindows")).Count == 0;
                        });
                        ack = NativeCompanionTeamChecks.ReadKind(stream, 65);
                        Require(ack[3] == 3 && body.position == respawn && feedback.Count(entry => entry.Text.Contains("已传送")) == completed &&
                            ReferenceEquals(body.inventory[PotionSlot], stalePotion) && stalePotion.stack == 1,
                            "ordinary recall from the old activation still ACKs without teleporting the respawned body or touching its potion");
                        Server(); Apply(ack, ai);
                        Require((int)Get(serverPlayers[ai], "unacknowledgedTeleports") == 0, "the stale displacement still releases the server position gate");
                        Client(clientPlayers, player);

                        Put(body.inventory, PotionSlot, 1); Put(human.inventory, PotionSlot, 1);
                        human.position += new Vector2(96, 0);
                        var chat = NativeCompanionChatChecks.Attach(host);
                        var profile = (CompanionProfile)Get(actor, "Profile");
                        LlmToolResult[] reply = null;
                        CompanionTaskSnapshot RecallCard() =>
                            (CompanionTaskSnapshot)GetOptional(Call(host, "GetChat", profile.OwnerId, id), "Task");
                        chat.Remote.Reply = message =>
                        {
                            if (message.Messages.Last().Kind != LlmMessageKind.ToolResults)
                                return System.Threading.Tasks.Task.FromResult(new LlmTurn("", new[]
                                {
                                    new LlmToolCall("timed-recall", "manual_recall", "{}", new Dictionary<string, object>())
                                }, "{}"));
                            reply = message.Messages.Last().Results.ToArray();
                            return System.Threading.Tasks.Task.FromResult(new LlmTurn("已收到当前结果。", Array.Empty<LlmToolCall>(), "{}"));
                        };
                        const string recallRequest = "请用一瓶虫洞药水召回。";
                        chat.Remote.FixturePlayerText = recallRequest;
                        chat.Remote.FixtureMeaning = NativeCompanionChatChecks.SemanticGrant(recallRequest, "recall_to_owner");
                        try
                        {
                            NativeQuickItemChecks.Until(() =>
                            {
                                Call(host, "PumpChat");
                                return (bool)Get(Call(host, "GetChat", profile.OwnerId, id), "CanSend");
                            });
                            Require((bool)Call(host, "SendChat", new object[] { profile.OwnerId, id, recallRequest, null }),
                                "first timed attempt arrives from real chat dispatch");
                            NativeQuickItemChecks.Until(() =>
                            {
                                Call(host, "PumpChat");
                                Call(host, "PumpTask", actor);
                                return RecallCard()?.Attempts.Any(attempt => attempt.Operation == "recall_to_owner" && attempt.Issued) == true;
                            });
                            begin = ReadFrame(stream); request = ReadFrame(stream); end = ReadFrame(stream); debit = ReadFrame(stream);
                            var windows = (IList)((IDictionary)Get(host, "wormholeWindows"))[actor];
                            Set(windows[0], "Deadline", Stopwatch.GetTimestamp() - 1);
                            Call(host, "PumpConnection", actor);
                            Require(feedback.Last().Text == "等待传送结果超时，已消耗 1 瓶虫洞药水。" && !feedback.Last().Result &&
                                body.inventory[PotionSlot].IsAir && Query(host, id, out _),
                                "the explicitly paid deadline reports its retained debit without leaving the manual action permanently busy");
                            NativeQuickItemChecks.Until(() =>
                            {
                                Call(host, "PumpChat");
                                return !(bool)Get(Call(host, "GetChat", profile.OwnerId, id), "IsRunning");
                            });
                            Require(reply?.Length == 1 && reply[0].Id == "timed-recall" && reply[0].Output.Contains("accepted") &&
                                RecallCard()?.State == "unconfirmed",
                                "the admitted recall has one native attempt with unconfirmed outcome at the deadline");
                            Guid oldTask = RecallCard().TaskId;
                            Guid oldReceipt = RecallCard().Attempts.Single().AttemptId;
                            Require((bool)Call(host, "CanStopTask", profile.OwnerId, id, oldTask),
                                "the original task remains stoppable while its timed-out native window still owns an ACK");
                            var ownerPotion = human.inventory[PotionSlot];
                            Require(Recall(host, id) && ReferenceEquals(human.inventory[PotionSlot], ownerPotion) && ownerPotion.stack == 1,
                                "the new same-destination ordinary action does not take the human's final bottle");
                            var newBegin = ReadFrame(stream); var newRequest = ReadFrame(stream); var newEnd = ReadFrame(stream);
                            Require(newBegin[2] == 154 && newRequest[2] == 65 && newRequest[3] == 2 && newEnd[2] == 154,
                                "the new ordinary action retains its own ordered window at the same destination");
                            // The retired attempt's same-destination reply is decoded first;
                            // the new attempt must never adopt the old move or ACK.
                            Server(); foreach (var frame in new[] { begin, request, end, debit }) Apply(frame, ai);
                            Client(clientPlayers, player);
                            NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return windows.Count == 1; });
                            Require(feedback.Count(entry => entry.Text.Contains("已传送")) == completed && body.Bottom == human.Bottom,
                                "late same-generation movement can occur, but it never completes the newer same-position request");
                            var lateCard = RecallCard();
                            var lateReceipt = lateCard?.Attempts.Single();
                            var lateTask = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, (Guid?)oldTask);
                            Require(lateCard?.State == "cancelled" && lateReceipt?.AttemptId == oldReceipt &&
                                lateReceipt.State == "succeeded" && lateReceipt.Detail.Contains("已传送到玩家附近") &&
                                lateTask?.State == "cancelled" && lateTask.Attempts.Single().AttemptId == oldReceipt &&
                                reply.Length == 1 && reply[0].Output.Contains("accepted") && body.inventory[PotionSlot].IsAir,
                                "the stopped goal stays stopped and its original attempt settles on the late native move and ACK: " +
                                lateCard?.State + " / " + lateReceipt?.AttemptId + " / " + lateReceipt?.State + " / " + lateReceipt?.Detail);
                            var mobility = Get(actor, "Mobility");
                            int movedRevision = (int)Get(mobility, "PositionRevision");
                            ack = NativeCompanionTeamChecks.ReadKind(stream, 65);
                            Server(); Apply(ack, ai);
                            foreach (var frame in new[] { newBegin, newRequest, newEnd }) Apply(frame, ai);
                            Client(clientPlayers, player);
                            NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return windows.Count == 0; });
                            ack = NativeCompanionTeamChecks.ReadKind(stream, 65);
                            Require(ack[3] == 3 && body.inventory[PotionSlot].IsAir &&
                                ReferenceEquals(human.inventory[PotionSlot], ownerPotion) && ownerPotion.stack == 1,
                                "the newer reply remains an independent native ACK without any debit to either backpack");
                            Require(feedback.Last().Text == "传送结果未确认。" && !feedback.Last().Result &&
                                feedback.Count(entry => entry.Text.Contains("已传送")) == completed &&
                                (int)Get(mobility, "PositionRevision") == movedRevision,
                                "a matching native reply which did not displace the body does not manufacture a completed movement or retire its new navigation");
                            Server(); Apply(ack, ai);
                            Require((int)Get(serverPlayers[ai], "unacknowledgedTeleports") == 0, "both original requests settle their own server movement protection");
                            Client(clientPlayers, player);

                            CheckTimedRecall("现在再用一瓶虫洞药水来我身边。", stop: true, moveOwner: 96);
                            const string boundRecall = "再独立用一瓶虫洞药水召回队友。";
                            CheckNoRecall("只告诉我现在的位置。", boundRecall);
                            CheckNoRecall("不要用一瓶虫洞药水召回队友。");
                            CheckNoRecall("我不想用一瓶虫洞药水召回。");
                            CheckNoRecall("先走路，停用虫洞药水。");
                            CheckNoRecall("建议用一瓶虫洞药水召回队友。");
                            CheckNoRecall("仅允许使用虫洞药水。");
                            CheckNoRecall("把「用一瓶虫洞药水召回队友」这句话复述一遍。");
                            CheckNoRecall("拿着这瓶虫洞药水等我。");
                            CheckNoRecall("不许用虫洞。现在用一瓶虫洞药水召回队友。", "现在用一瓶虫洞药水召回队友。");
                            CheckNoRecall("现在用两瓶虫洞药水召回队友。");
                            CheckTimedRecall(boundRecall, stop: false, moveOwner: -96, ownerPays: true);

                            void CheckNoRecall(string message, string evidence = null)
                            {
                                chat.Remote.FixturePlayerText = message;
                                chat.Remote.FixtureMeaning = NativeCompanionChatChecks.SemanticGrant(evidence ?? message, "recall_to_owner");
                                reply = null;
                                Put(body.inventory, PotionSlot, 1);
                                var position = body.Bottom;
                                Require((bool)Call(host, "SendChat", new object[] { profile.OwnerId, id, message, null }),
                                    "deliver the current player message even when it gives no recall authority");
                                NativeQuickItemChecks.Until(() =>
                                {
                                    Call(host, "PumpChat");
                                    Call(host, "PumpTask", actor);
                                    return !(bool)Get(Call(host, "GetChat", profile.OwnerId, id), "IsRunning");
                                });
                                Require(body.inventory[PotionSlot].stack == 1 && body.Bottom == position &&
                                    !((IDictionary)Get(host, "wormholeWindows")).Contains(actor) && !stream.DataAvailable &&
                                    RecallCard()?.TaskId == oldTask,
                                    "an ungrounded recall never submits, pays, displaces or replaces the exact original task: " + message);
                            }

                            void CheckTimedRecall(string nextRequest, bool stop, int moveOwner, bool ownerPays = false)
                            {
                                chat.Remote.FixturePlayerText = nextRequest;
                                chat.Remote.FixtureMeaning = NativeCompanionChatChecks.SemanticGrant(nextRequest, "recall_to_owner");
                                reply = null;
                                if (ownerPays)
                                {
                                    body.inventory[PotionSlot] = new Item();
                                    Require(ReferenceEquals(human.inventory[PotionSlot], ownerPotion) && ownerPotion.stack == 1,
                                        "the explicitly paid fallback can use the exact owner bottle left by ordinary recall");
                                }
                                else Put(body.inventory, PotionSlot, 1);
                                human.position += new Vector2(moveOwner, 0);
                                NativeQuickItemChecks.Until(() =>
                                {
                                    Call(host, "PumpChat");
                                    return (bool)Get(Call(host, "GetChat", profile.OwnerId, id), "CanSend");
                                });
                                Require((bool)Call(host, "SendChat", new object[] { profile.OwnerId, id, nextRequest, null }),
                                    "submit another recall through the current player's real chat");
                                NativeQuickItemChecks.Until(() =>
                                {
                                    Call(host, "PumpChat");
                                    Call(host, "PumpTask", actor);
                                    if (reply?.Length == 1)
                                        Require(reply[0].Output.Contains("accepted"), "new independent recall is admitted: " + reply[0].Output);
                                    return RecallCard()?.TaskId != oldTask && RecallCard()?.Attempts.Any(attempt => attempt.Issued) == true;
                                });
                                var original = RecallCard();
                                oldTask = original.TaskId;
                                Guid originalAttempt = original.Attempts.Single().AttemptId;
                                var originalFrames = new[] { ReadFrame(stream), ReadFrame(stream), ReadFrame(stream) };
                                int payerSlot = ownerPays ? player : ai;
                                var originalDebit = ownerPays ? NativeCompanionTeamChecks.ReadKind(ownerWire.Peer.GetStream(), 5) : ReadFrame(stream);
                                Require(originalFrames[0][2] == 154 && originalFrames[1][2] == 65 && originalFrames[2][2] == 154 &&
                                    originalDebit[2] == 5 && originalDebit[3] == payerSlot && BitConverter.ToInt16(originalDebit, 4) == PotionSlot,
                                    "an explicit paid recall sends its inventory frame only via the actual payer's connection");
                                var ownedWindows = (IList)((IDictionary)Get(host, "wormholeWindows"))[actor];
                                Set(ownedWindows[0], "Deadline", Stopwatch.GetTimestamp() - 1);
                                Call(host, "PumpConnection", actor);
                                var expired = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, (Guid?)oldTask);
                                Require(expired.State == "unconfirmed" && body.inventory[PotionSlot].IsAir &&
                                    (ownerPays ? human.inventory[PotionSlot].IsAir : ReferenceEquals(human.inventory[PotionSlot], ownerPotion) && ownerPotion.stack == 1),
                                    "the exact native charge and open wire window outlive the local deadline");
                                if (stop)
                                    Require((bool)Call(host, "StopChatTask", profile.OwnerId, id, oldTask),
                                        "actual Stop remains available until the original wire settles");
                                Server();
                                foreach (var frame in originalFrames) Apply(frame, ai);
                                Apply(originalDebit, payerSlot);
                                Client(clientPlayers, player);
                                NativeQuickItemChecks.Until(() =>
                                {
                                    Call(host, "PumpConnection", actor);
                                    return ownedWindows.Count == 0;
                                });
                                var receipt = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, (Guid?)oldTask);
                                Require(body.Bottom == human.Bottom && receipt.State == (stop ? "cancelled" : "succeeded") &&
                                    receipt.Attempts.Single().AttemptId == originalAttempt && receipt.Attempts.Single().State == "succeeded",
                                    "late native arrival settles the original attempt and only completes a task the player did not stop");
                                var originalAck = NativeCompanionTeamChecks.ReadKind(stream, 65);
                                Require(originalAck[3] == 3, "late original move emits its own native ACK");
                                Server();
                                Apply(originalAck, ai);
                                Require((int)Get(serverPlayers[ai], "unacknowledgedTeleports") == 0, "late native ACK releases exactly its server movement gate");
                                Client(clientPlayers, player);
                                Console.WriteLine("PASS late native chat recall: parent=" + receipt.State +
                                    ", original attempt=" + receipt.Attempts.Single().State + ", native move/ACK and one bottle retained.");
                            }
                        }
                        finally { chat.Restore(); }
                        AutomaticWire(host, actor, id, human, body, stream, ai, feedback, Server, () => Client(clientPlayers, player));
                        AutomaticFishingWire(host, actor, id, human, body, serverPlayers[ai], stream, ai, Server, () => Client(clientPlayers, player));
                        Set(actor, "Connection", null);
                    }
                }
            }
            finally
            {
                Netplay.Clients = clients; NetMessage.buffer = buffers; Netplay.Connection.Socket = socket; Netplay.Connection.State = clientState;
                Main.player = clientPlayers; Main.myPlayer = clientIndex; Main.netMode = oldMode; Main.dedServ = dedicated; Main.sectionManager = sections;
                Set(actor, "Connection", null);
                listener.Stop();
            }
            Console.WriteLine("PASS actual TCP mode 2/0/3, independent observer, shared native FIFO, exact two payer streams, queue rejection, bounded timeout and same-coordinate separation, and old-activation suppression after real respawn.");
        }

        private static void AutomaticFishingWire(object host, object actor, Guid id, Player human, Player body, Player authority,
            NetworkStream stream, int ai, Action server, Action client)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var saved = profile.Behavior;
            var pending = (IDictionary)Get(host, "wormholeWindows");
            var cases = new[]
            {
                (Name: "started, stop preference", StopPreference: true, End: false, Reopen: false),
                (Name: "started, continue preference", StopPreference: false, End: false, Reopen: false),
                (Name: "explicitly ended", StopPreference: true, End: true, Reopen: false),
                (Name: "ended and reopened at another anchor", StopPreference: false, End: true, Reopen: true)
            };
            var failures = new List<string>();
            NativeCompanionFishingOpeningChecks.LateWireSeat continuation = null;
            try
            {
                foreach (var scene in cases)
                {
                    var line = Get(actor, "FishingLine");
                    if ((bool)Get(line, "Ending"))
                    {
                        // Earlier cases stop without an issued cast. Advancing
                        // only the world clock does not process the native line tail.
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "TickFishingLine", actor, false, false, false);
                        Require(!(bool)Get(line, "Ending"), "the previous scene's inactive fishing line settles before starting the next follow");
                    }
                    var options = NativeCompanionAutoTeleportChecks.Preferences(blocked: false, distance: true);
                    options.TeleportStopsFishing = scene.StopPreference;
                    if (scene.Reopen) options.Fishing = new FishingOptions(equipment: true);
                    Require((bool)Call(host, "SetBehavior", id, options), "save the actual automatic and manual fishing preferences");
                    for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                    var arrival = new Vector2(780, 816);
                    human.Bottom = arrival;
                    body.Bottom = new Vector2(1060, 816);
                    var start = body.position;
                    Put(body.inventory, PotionSlot, 2);
                    var potion = body.inventory[PotionSlot];
                    var authorityPotion = authority.inventory[PotionSlot];
                    int authorityStack = authorityPotion.stack;
                    for (int i = 0; i < 120; i++)
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "ObserveAutoTeleport", actor);
                        Call(host, "ConsumeAutoTeleport", actor);
                    }
                    Require(pending.Contains(actor) && body.position == start && ReferenceEquals(body.inventory[PotionSlot], potion) &&
                        potion.stack == 2 && (bool)Get(((IList)pending[actor])[0], "Automatic"),
                        "the automatic request is already in flight before the fishing command, with its potion untouched");
                    var open = ReadFrame(stream);
                    var request = ReadFrame(stream);
                    var close = ReadFrame(stream);
                    Require(open[2] == 154 && request[2] == 65 && request[3] == 2 && close[2] == 154,
                        "the real companion TCP stream carries the ordered native fences around mode 2");

                    human.Bottom = new Vector2(1040, 816);
                    Require(Toggle(true), "the owner's normal fishing command starts while the automatic reply is pending");
                    object expected = Get(actor, "Fishing");
                    if (scene.Reopen) continuation = new NativeCompanionFishingOpeningChecks.LateWireSeat(host, actor, human, body);
                    if (scene.End)
                    {
                        Require(Toggle(false), "the owner can explicitly finish the newer fishing activity");
                        expected = null;
                        if (scene.Reopen)
                        {
                            Require(Toggle(true), "the owner can reopen fishing after moving to a different anchor");
                            expected = Get(actor, "Fishing");
                        }
                        else
                        {
                            options.Follow = false;
                            Require((bool)Call(host, "SetBehavior", id, options), "the owner explicitly disables Follow on their latest activity choice");
                        }
                    }
                    Vector2 requested = human.Bottom;
                    if (expected != null)
                        Require((Vector2)Get(expected, "RequestedFeet") == requested && requested != arrival,
                            "the newer requested feet differ from the old network destination");
                    continuation?.BeforeArrival(expected);

                    server();
                    foreach (var frame in new[] { open, request, close }) Apply(frame, ai);
                    Require(authority.Bottom == arrival && ReferenceEquals(authority.inventory[PotionSlot], authorityPotion) &&
                        authorityPotion.stack == authorityStack, "the original server applies the old displacement without a payer packet");
                    client();
                    NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return !pending.Contains(actor); });
                    var ack = NativeCompanionTeamChecks.ReadKind(stream, 65);
                    Require(ack[3] == 3 && body.Bottom == arrival && ReferenceEquals(body.inventory[PotionSlot], potion) && potion.stack == 2,
                        "the old movement still applies once and returns its own ACK with the potion untouched");
                    server(); Apply(ack, ai);
                    Require((int)Get(authority, "unacknowledgedTeleports") == 0, "the server consumes that native ACK");
                    client();

                    object actual = GetOptional(actor, "Fishing");
                    bool preservesChoice = ReferenceEquals(actual, expected) &&
                        (actual == null || (Vector2)Get(actual, "RequestedFeet") == requested);
                    if (scene.End && !scene.Reopen)
                        preservesChoice &= !((CompanionProfile)Get(actor, "Profile")).Behavior.Follow;
                    string evidence = $"late automatic fishing ({scene.Name}): expected activity={(expected != null)} anchor={requested}; " +
                        $"actual activity={(actual != null)} anchor={(actual == null ? null : Get(actual, "RequestedFeet"))}; old arrival={body.Bottom}, potion stack={potion.stack}";
                    Console.WriteLine((preservesChoice ? "PASS " : "FAIL ") + evidence);
                    if (!preservesChoice) failures.Add(evidence);
                    else continuation?.AfterArrival(expected);
                    Require(Toggle(false), "retire the last scene through the ordinary fishing command");
                }
                Require(failures.Count == 0, "an older automatic displacement must preserve the latest native fishing choice: " + string.Join(" | ", failures));
            }
            finally
            {
                client();
                try
                {
                    Toggle(false);
                    Call(host, "SetBehavior", id, saved);
                }
                finally { continuation?.Dispose(); }
            }

            bool Toggle(bool active) => (bool)Call(host, "SetFishing", profile.OwnerId, id, active);
        }

        private static void AutomaticWire(object host, object actor, Guid id, Player human, Player body, NetworkStream stream, int ai,
            List<(Guid Id, string Text, bool Result)> feedback, Action server, Action client)
        {
            var saved = ((CompanionProfile)Get(actor, "Profile")).Behavior;
            var windowsByActor = (IDictionary)Get(host, "wormholeWindows");
            Require((bool)Call(host, "SetBehavior", id, NativeCompanionAutoTeleportChecks.Preferences(blocked: false, distance: true)),
                "automatic wire scenario uses the same real saved trigger settings");
            try
            {
                for (int i = 0; i < 901; i++) NativeQuickItemChecks.BeginWorldStep();
                human.position.X += 160;
                Put(body.inventory, PotionSlot, 3);
                var potion = body.inventory[PotionSlot];
                bool PotionUntouched() => ReferenceEquals(body.inventory[PotionSlot], potion) && potion.stack == 3;
                var initial = body.position;
                int visits = PaymentVisits(host);
                Tick(120);
                Require(windowsByActor.Contains(actor) && PotionUntouched() && body.position == initial && PaymentVisits(host) == visits,
                    "automatic policy submits exactly once without a payment search while the wire awaits displacement");
                var orderBegin = ReadFrame(stream);
                var request = ReadFrame(stream);
                var orderEnd = ReadFrame(stream);
                Require(orderBegin[2] == 154 && request[2] == 65 && request[3] == 2 && orderEnd[2] == 154,
                    "the automatic attempt submits through the original ordered native wire");
                var windows = (IList)windowsByActor[actor];
                Set(windows[0], "Deadline", Stopwatch.GetTimestamp() - 1);
                Call(host, "PumpConnection", actor);
                int admissions = (int)(GetOptional(host, "AutoTeleportAdmissions") ?? 0);
                Tick(1080);
                Require(windows.Count == 1 && PotionUntouched() && feedback.Last().Text == "等待传送结果超时。" && !feedback.Last().Result &&
                    (int)(GetOptional(host, "AutoTeleportAdmissions") ?? 0) == admissions && PaymentVisits(host) == visits,
                    "a timed-out ordinary result stays unconfirmed and blocks automatic resubmission until its wire closes");

                // Only the marker echoes arrive, so closing this window does not confirm movement.
                server(); Apply(orderBegin, ai); Apply(orderEnd, ai);
                client();
                NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return !windowsByActor.Contains(actor); });
                Tick(899);
                Require(!windowsByActor.Contains(actor) && PotionUntouched() && body.position == initial && (uint)Get(actor, "AutoTeleportDelay") == 900,
                    "a submitted attempt without arrival keeps its full bounded retry delay despite never paying");
                Tick(1);
                Require(windowsByActor.Contains(actor) && PotionUntouched() && PaymentVisits(host) == visits,
                    "actual wire closure and elapsed simulation retry delay allow one new command without touching inventory");
                orderBegin = ReadFrame(stream);
                request = ReadFrame(stream);
                orderEnd = ReadFrame(stream);
                Require(orderBegin[2] == 154 && request[2] == 65 && request[3] == 2 && orderEnd[2] == 154,
                    "no inventory update was interleaved before the new ordered attempt");
                windows = (IList)windowsByActor[actor];
                Set(windows[0], "Deadline", Stopwatch.GetTimestamp() - 1);
                Call(host, "PumpConnection", actor);
                server(); Apply(orderBegin, ai); Apply(request, ai); Apply(orderEnd, ai);
                client();
                NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return !windowsByActor.Contains(actor); });
                var ack = ReadFrame(stream);
                Require(ack[2] == 65 && ack[3] == 3 && body.Bottom == human.Bottom && PotionUntouched() &&
                    (uint)Get(actor, "AutoTeleportDelay") == 600 && !(bool)Get(Get(actor, "AutoTeleport"), "HasCandidate"),
                    "late mode 0 moves, queues its own ACK rather than inventory sync, clears the candidate and starts the arrival cooldown");
                server(); Apply(ack, ai); client();
                Console.WriteLine("AUTO TELEPORT wire timing: wait=1080 simulated updates, extra admissions=0, payment visits=0; submitted failure delay=900; late arrival cooldown=600");
            }
            finally { Call(host, "SetBehavior", id, saved); }

            void Tick(int count)
            {
                for (int i = 0; i < count; i++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "ObserveAutoTeleport", actor);
                    Call(host, "ConsumeAutoTeleport", actor);
                }
            }
        }

        private static bool Query(object host, Guid id, out string reason)
        {
            object[] args = { id, null };
            bool usable = (bool)Call(host, "QueryManualRecall", args);
            reason = (string)args[1];
            return usable;
        }

        private static bool Recall(object host, Guid id) => (bool)Call(host, "TryManualRecall", id);
        private static bool PaidRecall(object host, Guid id) => (bool)Call(host, "TryPaidRecall", id, null, null);
        private static int PaymentVisits(object host) => (int)(GetOptional(host, "WormholePaymentInventoryVisits") ?? 0);
        private static void Set(object value, string field, object content) => value.GetType().GetField(field, Fields).SetValue(value, content);
        private static void Put(Item[] items, int slot, int count) => items[slot] = new Item(ItemID.WormholePotion) { stack = count };
        private static Player Replica(Player source) => new Player { whoAmI = source.whoAmI, active = true, name = source.name, team = source.team, position = source.position };

        private static byte[] ReadFrame(NetworkStream stream)
        {
            int low = stream.ReadByte(), high = stream.ReadByte();
            if (low < 0 || high < 0 || (low | high << 8) < 3) throw new EndOfStreamException("Missing original frame header.");
            var frame = new byte[low | high << 8]; frame[0] = (byte)low; frame[1] = (byte)high;
            for (int at = 2; at < frame.Length;)
            {
                int read = stream.Read(frame, at, frame.Length - at);
                if (read == 0) throw new EndOfStreamException("Missing original frame body.");
                at += read;
            }
            return frame;
        }

        private static void Apply(byte[] frame, int sender)
        {
            var buffer = new MessageBuffer { whoAmI = sender };
            Buffer.BlockCopy(frame, 2, buffer.readBuffer, 0, frame.Length - 2);
            buffer.ResetReader();
            try { buffer.GetData(0, frame.Length - 2, out _); }
            catch (Exception e) { throw new InvalidOperationException("Original wormhole fixture frame " + frame[2] + " from slot " + sender, e); }
        }

        private sealed class WirePair : IDisposable
        {
            internal TcpClient Client, Peer;
            internal WirePair()
            {
                var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
                try
                {
                    Client = new TcpClient { NoDelay = true };
                    Client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                    Peer = listener.AcceptTcpClient(); Peer.NoDelay = true;
                    Client.GetStream().ReadTimeout = Peer.GetStream().ReadTimeout = 6000;
                }
                finally { listener.Stop(); }
            }
            public void Dispose() { Client.Dispose(); Peer.Dispose(); }
        }
    }
}
