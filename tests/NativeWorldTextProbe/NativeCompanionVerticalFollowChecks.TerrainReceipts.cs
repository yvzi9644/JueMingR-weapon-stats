using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.Testing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Net.Sockets;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static List<Point> r5TerrainRequests;

        private static bool R5CaptureTerrainRequest(byte[] data)
        {
            if (data[2] == MessageID.SpawnTileData)
                r5TerrainRequests.Add(new Point(BitConverter.ToInt32(data, 3), BitConverter.ToInt32(data, 7)));
            return false;
        }

        private static void R5ReceiveTerrain(int section)
        {
            // Re-deliver the existing tiles through the original client
            // decoder. A sent request alone never marks a section loaded.
            var packet = new MessageBuffer { whoAmI = 256 };
            using (var bytes = new MemoryStream(packet.readBuffer, writable: true))
            {
                bytes.WriteByte(MessageID.TileSection);
                NetMessage.CompressTileBlock(section * Main.sectionWidth, 0, (short)Main.sectionWidth, (short)Main.sectionHeight, bytes);
                packet.ResetReader();
                packet.GetData(0, (int)bytes.Position, out int type);
                Require(type == MessageID.TileSection && Main.sectionManager.TileLoaded(section * Main.sectionWidth, 95),
                    "the original tile packet loads its own requested section");
            }
        }

        private static void R5TerrainReceiptScenarios(object context, object host, object profiles, Player human)
        {
            var formerSections = Main.sectionManager;
            var formerSocket = Netplay.Connection.Socket;
            var formerBuffer = NetMessage.buffer[256];
            int formerMode = Main.netMode, formerState = Netplay.Connection.State;
            var relay = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            var patch = new Harmony("JueMingR.Tests.NavigationTerrainReceipts");
            var listener = new TcpListener(IPAddress.Loopback, 0);
            ExceptionDispatchInfo first = null;
            listener.Start();
            try
            {
                using (var client = new TcpClient())
                {
                    client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                    using (listener.AcceptTcpClient())
                    {
                        Netplay.Connection.Socket = new TcpSocket(client);
                        Netplay.Connection.State = 10;
                        NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                        r5TerrainRequests = new List<Point>();
                        patch.Patch(AccessTools.Method(typeof(NetMessage), "SendPacketToServer"), prefix:
                            new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(R5CaptureTerrainRequest))
                            { after = new[] { "JueMingR.Companions" } });
                        // Complete the actual runtime's local-to-guest
                        // session handoff before creating the test actors.
                        // Otherwise that handoff recalls the first actor.
                        Main.netMode = 1;
                        Main.sectionManager = new WorldSections(5, 2);
                        Main.sectionManager.SetSectionLoaded(0, 0);
                        Call(context, "UpdateRuntime");
                        Main.netMode = formerMode;
                        foreach (string kind in new[] { "blocked", "distance", "ack", "blocked-jump", "distance-jump" })
                        {
                            using (var run = new NativeFollowWorld(context, host, profiles, human, "r5-" + kind,
                                new Vector2(192 * 16 - (kind == "blocked" ? 16 : 10), 95 * 16), new Vector2(200 * 16 - 2, 95 * 16), () =>
                                {
                                    Fill(181, 218, 95, TileID.Stone);
                                    // Two tiles are jumpable. Keep that original
                                    // control and use a real wall for exact timer
                                    // measurements, so a shortcut cannot end the
                                    // distance condition or reset blocked time.
                                    int top = kind == "blocked" || kind == "distance" ? 80 : 93;
                                    for (int row = top; row <= 94; row++) Fill(192, 192, row, TileID.Stone);
                                    // A backward probe can otherwise earn eight
                                    // pixels of progress and reset the clock.
                                    if (kind == "blocked")
                                        for (int row = top; row <= 94; row++) Fill(189, 189, row, TileID.Stone);
                                }, worldWidth: 420))
                                Guest(run, 3, packets => R5ContactWormhole(host, human, run, packets, kind));
                        }
                        using (var run = new NativeFollowWorld(context, host, profiles, human, "r5-two-sections",
                            new Vector2(598 * 16 + 8, 95 * 16), new Vector2(200 * 16 - 2, 95 * 16),
                            () => Fill(181, 640, 95, TileID.Stone), worldWidth: 820))
                            Guest(run, 5, packets => R5OwnerAndEscapeSections(host, human, run));
                        using (var run = new NativeFollowWorld(context, host, profiles, human, "r6-station-section",
                            new Vector2(187 * 16 + 8, 95 * 16), new Vector2(200 * 16 - 2, 95 * 16),
                            () => Fill(181, 218, 95, TileID.Stone), worldWidth: 420))
                            Guest(run, 3, packets => R6FixedStandSection(host, human, run));
                        using (var run = new NativeFollowWorld(context, host, profiles, human, "terrain-first-demand",
                            new Vector2(187 * 16 + 8, 95 * 16), new Vector2(200 * 16 - 2, 95 * 16),
                            () => Fill(174, 219, 95, TileID.Stone), worldWidth: 420))
                        {
                            run.JoinPeer("terrain-later-demand", new Vector2(184 * 16 + 8, 95 * 16));
                            Guest(run, 3, packets => IndependentTerrainBudgets(host, human, run));
                        }
                    }
                }
            }
            finally
            {
                patch.UnpatchAll(patch.Id);
                r5TerrainRequests = null;
                listener.Stop();
                Netplay.Connection.Socket = formerSocket;
                Netplay.Connection.State = formerState;
                NetMessage.buffer[256] = formerBuffer;
                Main.sectionManager = formerSections;
                Main.netMode = formerMode;
                Call(context, "UpdateRuntime");
            }
            first?.Throw();

            void Guest(NativeFollowWorld run, int sectionWidth, Action<List<byte[]>> scenario)
            {
                var packets = new List<byte[]>();
                using (var connection = Connect())
                using (var peer = run.PeerActor != null ? Connect() : null)
                {
                    try
                    {
                        r5TerrainRequests.Clear();
                        Main.netMode = 1;
                        Main.sectionManager = new WorldSections(sectionWidth, 2);
                        Main.sectionManager.SetSectionLoaded(0, 0);
                        Set(run.Actor, "Connection", connection);
                        EnsureNavigationWorld(host);
                        if (peer != null) Set(run.PeerActor, "Connection", peer);
                        scenario(packets);
                    }
                    catch (BusinessAssertionException failure)
                    {
                        Console.WriteLine("R5 terrain receipt failure " + failure);
                        if (first == null) first = ExceptionDispatchInfo.Capture(failure);
                    }
                    finally
                    {
                        if (peer != null)
                        {
                            Call(host, "RetireWormholes", run.PeerActor);
                            Set(run.PeerActor, "Connection", null);
                        }
                        Call(host, "RetireWormholes", run.Actor);
                        Set(run.Actor, "Connection", null);
                        Main.netMode = formerMode;
                        Main.sectionManager = formerSections;
                    }
                }

                IDisposable Connect() => (IDisposable)Activator.CreateInstance(relay, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { (Action<byte[]>)(bytes => packets.Add(bytes)), (Action)(() => { }) }, null);
            }
        }

        private static void R6FixedStandSection(object host, Player human, NativeFollowWorld run)
        {
            const int ack = 58, floor = 95, border = 200;
            var body = run.Body;
            Vector2 anchor = human.Bottom;
            Vector2 start = body.Bottom;
            var task = R5SubmitMove(host, run.Actor, human);
            int missing = 0, firstFoot = -1, arrived = -1, stable = 0;
            Vector2 chosen = default;
            bool premature = false, wrong = false;
            for (int frame = 0; frame < 380 && (stable < 12 || arrived < 0); frame++)
            {
                if (frame == ack) R5ReceiveTerrain(1);
                run.Step(NativeAxisTo(human, anchor.X - 68f));
                var travel = GetOptional(run.Actor, "TaskTravel");
                if (firstFoot < 0 && travel != null)
                {
                    firstFoot = frame;
                    chosen = (Vector2)Get(travel, "Feet");
                }
                if (travel == null && !Main.sectionManager.TileLoaded(border, floor)) missing++;
                string state = R5MoveState(host, run.Actor, task);
                bool contact = Math.Abs(body.Bottom.X - anchor.X) <= body.width && OnFloor(body, floor) &&
                    Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .5f &&
                    Math.Abs(body.velocity.X) <= .5f && Math.Abs(body.velocity.Y) <= .5f;
                if (frame < ack && (state == "succeeded" || body.Right.X > border * 16f ||
                    Math.Abs(body.Bottom.X - start.X) > 2f)) premature = true;
                stable = contact ? Math.Min(12, stable + 1) : 0;
                if (state == "succeeded" && arrived < 0)
                {
                    arrived = frame;
                    wrong = stable < 12;
                }
            }
            bool requested = r5TerrainRequests.Exists(point => Netplay.GetSectionX(point.X) == 1);
            Console.WriteLine($"R6 fixed terrain anchor={anchor} knownFeet={Main.sectionManager.TileLoaded(border - 1, floor)} " +
                $"owner={human.Bottom} missingFrames={missing} requested={requested} ack={ack} firstFoot={firstFoot}:{chosen} " +
                $"arrived={arrived} stable={stable} premature={premature} wrongSide={wrong} relocations={run.NativeRelocations}");
            Require(requested && missing == ack && firstFoot >= ack && chosen == anchor && arrived > firstFoot && stable == 12 &&
                human.Bottom.X <= anchor.X - 35f && !premature && !wrong && run.NativeRelocations == 0,
                "the genuine section decoder reopens exactly the frozen sub-tile stand after its shoulder data arrives");
        }

        private static void IndependentTerrainBudgets(object host, Player human, NativeFollowWorld run)
        {
            // Both bodies passively read this edge. Only A is initially
            // assigned the actual stand that needs the neighboring section.
            var anchor = Call(host, "CaptureTaskSendAnchor", human);
            Vector2 frozen = human.Bottom;
            var first = R5SubmitMove(host, run.Actor, human);
            // Stage the real waiting task before starting the link pump;
            // the first captured send is then an opportunity for A as well.
            for (int step = 0; step < 2 && R5MoveState(host, run.Actor, first) != "waiting"; step++)
            {
                NativeQuickItemChecks.BeginWorldStep();
                Call(host, "EnsureTaskSearchFrame");
                Call(host, "PumpTask", run.Actor);
            }
            Require(R5MoveState(host, run.Actor, first) == "waiting", "A actually read the missing section before the first packet");
            var firstProfile = (CompanionProfile)Get(run.Actor, "Profile");
            var secondProfile = (CompanionProfile)Get(run.PeerActor, "Profile");
            var secondIdentity = new CompanionTaskIdentity(secondProfile.OwnerId, secondProfile.Id,
                (long)Get(host, "session"), (long)Get(run.PeerActor, "Generation"), secondProfile.DataEpoch);
            var move = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "here" });
            CompanionTaskSnapshot second = null;
            int third = -1, fourth = -1, frame = 0;
            bool premature = false, secondBlocked = false;
            for (; frame < 1100 && (fourth < 0 || frame < fourth + 6); frame++)
            {
                run.Step(NativeAxisTo(human, frozen.X - 68f));
                int requests = Requests();
                if (third < 0 && requests == 3)
                {
                    third = frame;
                    second = (CompanionTaskSnapshot)Call(host, "SubmitTask", secondIdentity, "同一位置第二次独立委托",
                        new[] { move }, anchor, Guid.NewGuid());
                    Require(second.State == "accepted", "a second real task can ask for the same still-unreceived terrain");
                }
                if (fourth < 0 && requests == 4) fourth = frame;
                string a = R5MoveState(host, run.Actor, first), b = R5MoveState(host, run.PeerActor, second);
                premature |= a == "succeeded" || b == "succeeded" || Main.sectionManager.TileLoaded(200, 95);
                secondBlocked |= b == "blocked";
            }
            var firstState = R5MoveState(host, run.Actor, first);
            var secondState = R5MoveState(host, run.PeerActor, second);
            Console.WriteLine($"TERRAIN separate work send3={third} send4={fourth} A={firstState} B={secondState} earlyB={secondBlocked}");
            Require(third >= 0 && fourth >= third + 360 && Requests() == 4 && firstState == "blocked" && secondState == "waiting" &&
                !secondBlocked && !premature,
                "A exhausts only its own three sends, B does not inherit that result, and B's new native send respects A's outstanding backoff");

            Call(host, "StopTask", firstProfile.OwnerId, firstProfile.Id, first.TaskId);
            R5ReceiveTerrain(1);
            for (int step = 0; step < 380 && R5MoveState(host, run.PeerActor, second) != "succeeded"; step++)
                run.Step(NativeAxisTo(human, frozen.X - 68f));
            Require(R5MoveState(host, run.Actor, first) == "cancelled" && R5MoveState(host, run.PeerActor, second) == "succeeded" &&
                Requests() == 4 && Vector2.Distance(run.Peer.Bottom, frozen) <= run.Peer.width && OnFloor(run.Peer, 95) && run.NativeRelocations == 0,
                "retiring A does not retire B; only decoded terrain permits B's actual fixed stand without further requests");

            int Requests()
            {
                int count = 0;
                foreach (var point in r5TerrainRequests)
                    if (Netplay.GetSectionX(point.X) == 1 && Netplay.GetSectionY(point.Y) == 0) count++;
                return count;
            }
        }

        private static void R5ContactWormhole(object host, Player human, NativeFollowWorld run, List<byte[]> packets, string kind)
        {
            const int slot = 44;
            var body = run.Body;
            var navigator = Navigator(run.Actor);
            var profile = (CompanionProfile)Get(run.Actor, "Profile");
            Vector2 start = body.Bottom;
            bool receives = kind == "ack", distance = kind.StartsWith("distance", StringComparison.Ordinal);
            bool canJump = kind.EndsWith("jump", StringComparison.Ordinal);
            bool withinDistance = false;
            var potion = body.inventory[slot] = new Item(ItemID.WormholePotion);
            // A newly supplied slot is broadcast even without a recall. Send
            // the real inventory baseline before enabling the observer, then
            // reject every additional slot write in its measurement window.
            var enter = NavigationType(host.GetType().Assembly, "CompanionHooks").GetMethod("Enter", ReflectionMembers);
            using ((IDisposable)enter.Invoke(null, new object[] { run.Actor, body.Center, false, false }))
                Call(host, "PublishSlots", run.Actor, true);
            bool PotionSync(byte[] bytes) => bytes[2] == MessageID.SyncEquipment && BitConverter.ToInt16(bytes, 4) == slot;
            Require(packets.FindAll(PotionSync).Count == 1, "the connected guest has delivered the supplied potion slot exactly once");
            int baseline = packets.Count;
            Require((bool)Call(host, "SetBehavior", profile.Id, NativeCompanionAutoTeleportChecks.Preferences(blocked: !distance, distance: distance)),
                "the genuine guest actor enables only the configured automatic recall branch");
            var query = AccessTools.Method(host.GetType(), "QueryManualRecall");
            var args = new object[] { profile.Id, null };
            Require((bool)query.Invoke(host, args), "a known legal adjacent wormhole destination really exists: " + args[1]);
            int sentAt = -1, waits = 0, settled = 0;
            int nextPacket = packets.Count;
            for (int frame = 0; frame < (receives ? 270 : 190) && sentAt < 0 && settled < 12; frame++)
            {
                if (receives && frame == 85) R5ReceiveTerrain(1);
                run.Step();
                withinDistance |= Vector2.DistanceSquared(body.Center, human.Center) <= 80 * 80;
                if (frame < 3 || frame == 85 || frame % 60 == 59)
                    Console.WriteLine($"R5 terrain {kind} t={frame} mode={Main.netMode} known={Main.sectionManager.TileLoaded(200, 95)} " +
                        $"owner={human.Bottom}/{human.velocity} body={body.Bottom}/{body.velocity} contact={GetOptional(navigator, "AwaitingCell")} " +
                        $"waiting={Get(navigator, "HasBoundedFollowWait")} band={Call(navigator, "WithinOwnerFollowBand", body)} " +
                        $"temporary={Get(navigator, "TemporaryControl")} ownerCell={GetOptional(navigator, "missingContact")} " +
                        $"route={Get(navigator, "QueryStatus")} status={Get(run.Actor, "Status")} action={RouteStep(run.Actor)}");
                if (GetOptional(navigator, "AwaitingCell") is Point cell && cell.X == 200) waits++;
                for (; nextPacket < packets.Count; nextPacket++)
                    if (IsRecall(packets[nextPacket])) sentAt = frame;
                bool near = receives && frame >= 85 && body.Bottom.X > start.X + 36f &&
                    Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing;
                settled = near ? settled + 1 : 0;
            }
            var submissions = packets.FindAll(IsRecall);
            bool requested = r5TerrainRequests.Exists(p => Netplay.GetSectionX(p.X) == 1);
            Console.WriteLine($"R5 wormhole owner-contact kind={kind} waits={waits} requested={requested} sentAt={sentAt} " +
                $"submissions={submissions.Count} stable={settled} feet={body.Bottom}/{human.Bottom}");
            if (!receives)
            {
                R5ReceiveTerrain(1);
                Call(host, "RequestSharedTerrain");
            }
            Require((distance || requested) && waits >= 60 &&
                (canJump ? withinDistance && body.Left.X > 193 * 16 && submissions.Count == 0 :
                 receives ? sentAt < 0 && submissions.Count == 0 && settled == 12 :
                 sentAt == (distance ? 119 : 179) && submissions.Count == 1),
                "a jumpable wall permits real progress while a blocked body observes the bounded wait or distance timer exactly once");
            Console.WriteLine($"R5 recall potion kind={kind} stack={potion.stack} same={ReferenceEquals(body.inventory[slot], potion)} " +
                $"sync={packets.FindAll(PotionSync).Count}");
            Require(ReferenceEquals(body.inventory[slot], potion) && potion.stack == 1 &&
                packets.FindIndex(baseline, PotionSync) == -1,
                "automatic recall neither changes nor synchronizes the potion slot");
            if (submissions.Count == 1)
                Require(Math.Abs(BitConverter.ToSingle(submissions[0], 6) + body.width * .5f - (human.Bottom.X - 16f)) <= 1f,
                    "the original style-3 request uses the known adjacent fallback while owner contact is still unknown");

            bool IsRecall(byte[] frame) => frame[2] == MessageID.TeleportEntity && frame[3] == 2;
        }

        private static void R5OwnerAndEscapeSections(object host, Player human, NativeFollowWorld run)
        {
            Main.sectionManager.SetSectionLoaded(2, 0);
            var body = run.Body;
            var navigation = Navigator(run.Actor);
            // Guest body controls read the companion's native observation
            // table, which is distinct from the foreground player's NPCs.
            Call(host, "EnsureNpcObservation");
            var observed = (NPC[])Get(host, "observedNpcs");
            var saved = observed[0];
            var threat = new NPC();
            threat.SetDefaults(NPCID.Zombie);
            threat.active = true;
            threat.whoAmI = 0;
            threat.damage = 1;
            threat.Bottom = body.Bottom - new Vector2(12f, 0f);
            observed[0] = threat;
            try
            {
                int simultaneous = -1, requestedOwner = -1, requestedEscape = -1, afterEscape = -1, afterOwner = -1;
                int ownerClaims = 0, escapeClaims = 0;
                Vector2 start = body.Bottom;
                var demands = (IDictionary)Get(host, "terrainRequested");
                bool ClaimedThisUpdate(int section)
                {
                    if (!(demands[section * 65536] is object demand)) return false;
                    foreach (var claim in (IEnumerable)Get(demand, "Claims"))
                        if (ReferenceEquals(Get(claim, "Actor"), run.Actor) && (uint)Get(claim, "LastSeen") == Main.GameUpdateCount) return true;
                    return false;
                }
                for (int frame = 0; frame < 230; frame++)
                {
                    if (frame == 35) R5ReceiveTerrain(3);
                    if (frame == 95) { threat.active = false; R5ReceiveTerrain(1); }
                    run.Step(betweenFollowers: () =>
                    {
                        if (!(bool)Get(navigation, "TemporaryControl") ||
                            !(GetOptional(navigation, "missingContact") is Point contact) || Netplay.GetSectionX(contact.X) != 1 ||
                            !(GetOptional(navigation, "awaitingCell") is Point routeCell) || Netplay.GetSectionX(routeCell.X) != 3) return;
                        if (simultaneous < 0) simultaneous = frame;
                        // Read after Control submits dependencies and before
                        // the update's separate environment observer runs.
                        if (ClaimedThisUpdate(1)) ownerClaims++;
                        if (ClaimedThisUpdate(3)) escapeClaims++;
                    });
                    if (requestedOwner < 0 && r5TerrainRequests.Exists(p => Netplay.GetSectionX(p.X) == 1)) requestedOwner = frame;
                    if (requestedEscape < 0 && r5TerrainRequests.Exists(p => Netplay.GetSectionX(p.X) == 3)) requestedEscape = frame;
                    if (frame < 4 || frame == 34 || frame >= 35 && frame < 50 && frame % 3 == 0 || frame == 96)
                        Console.WriteLine($"R5 terrain dual t={frame} known={Main.sectionManager.TileLoaded(200, 95)}/{Main.sectionManager.TileLoaded(600, 95)} " +
                            $"temp={Get(navigation, "TemporaryControl")} contact={GetOptional(navigation, "missingContact")} " +
                            $"route={GetOptional(navigation, "awaitingCell")} body={body.Bottom}/{body.velocity} hit={threat.Hitbox.Intersects(body.Hitbox)} keys={body.controlLeft}/{body.controlRight}/{body.controlJump} act={RouteStep(run.Actor)}");
                    // A real evasive jump can clear the NPC vertically and turn
                    // back toward the owner before its horizontal travel is a tile.
                    // Require the escape controls and actual loss of contact while
                    // the other request is still pending.
                    if (frame == 34) Require(threat.Hitbox.Intersects(body.Hitbox) && body.Bottom == start,
                        "without a terrain receipt the trapped companion remains in contact");
                    if (afterEscape < 0 && frame >= 35 && frame < 95 && GetOptional(navigation, "missingContact") is Point awaiting &&
                        Netplay.GetSectionX(awaiting.X) == 1 && GetOptional(navigation, "awaitingCell") == null &&
                        (bool)Get(navigation, "TemporaryControl") && body.controlRight && body.Bottom.X > start.X &&
                        Vector2.Distance(body.Bottom, start) > 16f && !threat.Hitbox.Intersects(body.Hitbox))
                        afterEscape = frame;
                    if (afterOwner < 0 && frame >= 95 && !(bool)Get(navigation, "TemporaryControl") &&
                        GetOptional(navigation, "missingContact") == null && body.controlLeft && body.velocity.X < -.5f) afterOwner = frame;
                }
                Console.WriteLine($"R5 dual terrain simultaneous={simultaneous} primaryRequests={requestedOwner}/{requestedEscape} " +
                    $"controlClaims={ownerClaims}/{escapeClaims} escapeContinues={afterEscape} followContinues={afterOwner} owner={human.Bottom} body={body.Bottom}");
                Require(simultaneous >= 0 && requestedOwner >= 0 && requestedEscape >= 0 && requestedOwner != requestedEscape &&
                    requestedOwner < 35 && requestedEscape < 35 && ownerClaims > 0 && escapeClaims > 0 &&
                    afterEscape >= 35 && afterOwner >= 95 && run.NativeRelocations == 0,
                    "real escape and owner contact request different sections and each native acknowledgement permits its own movement");
            }
            finally { observed[0] = saved; }
        }

    }
}
