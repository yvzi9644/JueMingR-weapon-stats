using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Net.Sockets;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Pre-admitted two-role loopback, with original senders and original
    // MessageBuffer receiving wallet, visual-effect, health and buff data.
    internal static class NativeCompanionSupplyWireChecks
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal static void Run(object host, object actor, Player human, NPC nurse)
        {
            var body = (Player)Get(actor, "Body");
            int actorSlot = body.whoAmI, humanSlot = human.whoAmI;
            var priorSocket = Netplay.Connection.Socket;
            var oldArchivePrimary = GetOptional(host, "ownerArchivePrimary");
            var oldArchiveSocket = GetOptional(host, "ownerArchiveSocket");
            int priorState = Netplay.Connection.State;
            var priorActorConnection = GetOptional(actor, "Connection");
            var priorBuffers = NetMessage.buffer;
            var primaryPlayers = Main.player;
            var primaryClients = Netplay.Clients;
            var primaryNpcs = Main.npc;
            var fixtureWorld = Main.ActiveWorldFileData;
            var originalWorldId = fixtureWorld.UniqueId;
            var originalTiles = Main.tile;
            var originalSections = Main.sectionManager;
            var originalBodyPosition = body.position;
            var originalHumanPosition = human.position;
            var originalNursePosition = nurse.position;
            int originalTilesX = Main.maxTilesX, originalTilesY = Main.maxTilesY;
            int originalSectionsX = Main.maxSectionsX, originalSectionsY = Main.maxSectionsY;
            float originalRightWorld = Main.rightWorld;
            var activeTimes = AccessTools.Field(typeof(ActiveSections), "LastActiveTime");
            object previousTimes = activeTimes.GetValue(null);
            int originalHomeX = nurse.homeTileX, originalHomeY = nurse.homeTileY;
            var originalNpcSlots = primaryNpcs.Take(4).ToArray();
            int mode = Main.netMode, local = Main.myPlayer;
            bool dedicated = Main.dedServ;
            var send = AccessTools.Method(typeof(NetMessage), "SendPacket");
            var outlets = new Harmony("JueMingR.Tests.QuickItemOutlets");
            var listener = new TcpListener(IPAddress.Loopback, 0);
            TcpClient humanClient = null, humanPeer = null, actorPeer = null;
            object connection = null;
            Action restoreChat = null;
            listener.Start();
            try
            {
                if (Convert.ToInt32(Get(Terraria.Net.NetManager.Instance, "_moduleCount")) == 0)
                    Terraria.Initializers.NetworkInitializer.Load();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                humanClient = new TcpClient { NoDelay = true };
                humanClient.Connect(IPAddress.Loopback, port);
                humanPeer = listener.AcceptTcpClient();
                humanPeer.GetStream().ReadTimeout = 5000;
                var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
                connection = Activator.CreateInstance(connectionType, Flags, null, new object[] { "127.0.0.1", port }, null);
                Call(connection, "Start");
                NativeQuickItemChecks.Until(listener.Pending);
                actorPeer = listener.AcceptTcpClient();
                actorPeer.GetStream().ReadTimeout = 5000;
                Set(actor, "Connection", connection);

                ClearCoins(body);
                ClearCoins(human);
                body.inventory[50] = NativeCoinChecks.Coin(ItemID.CopperCoin, 3);
                human.bank4.item[17] = NativeCoinChecks.Coin(ItemID.GoldCoin, 1);
                body.statLife = Math.Max(1, body.statLifeMax2 - 70);
                body.AddBuff(BuffID.Poisoned, 600);
                PrepareInitialPublication(actor, body);
                var serverBody = Replica(body);
                var serverHuman = Replica(human);
                var oldActorCoins = ItemSignatures(body);
                var oldHumanCoins = ItemSignatures(human);
                long oldBalance = NativeRecoveryServiceChecks.Total(body) + NativeRecoveryServiceChecks.Total(human);

                // Feed the original packet contracts through the ready
                // companion stream; 60 has no generation in its own payload.
                outlets.Unpatch(send, HarmonyPatchType.Prefix, outlets.Id);
                Main.netMode = 1;
                NetMessage.buffer = new MessageBuffer[257];
                for (int i = 0; i < 257; i++) NetMessage.buffer[i] = new MessageBuffer { whoAmI = i };
                Netplay.Connection.Socket = new TcpSocket(humanClient);
                Netplay.Connection.State = 10;
                // The wider loopback world cannot reuse the 120x120 world's
                // persisted zones. Preserve the pre-admitted host and players.
                fixtureWorld.UniqueId = Guid.NewGuid();
                Main.maxTilesX = 600; Main.maxTilesY = 160;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.maxSectionsX = 3; Main.maxSectionsY = 2;
                Main.tile = new Tile[600, 160];
                for (int x = 0; x < 600; x++)
                    for (int y = 0; y < 160; y++) Main.tile[x, y] = new Tile();
                Main.sectionManager = new WorldSections(3, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                // Wait for this socket's actual interaction rules before any
                // service. Pump only the document, leaving wire frames intact.
                var zones = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones", true);
                var pumpZones = AccessTools.Method(zones, "Pump");
                var gameDirectory = new[] { Get(host, "zoneGameDirectory") };
                NativeQuickItemChecks.Until(() =>
                {
                    pumpZones.Invoke(null, gameDirectory);
                    return (bool)AccessTools.Property(zones, "CanEdit").GetValue(null);
                });
                body.position = new Vector2(185 * 16, 58 * 16);
                nurse.position = body.position + new Vector2(24, 0);
                nurse.homeTileX = 187; nurse.homeTileY = 60;
                primaryNpcs[nurse.whoAmI] = new NPC { whoAmI = nurse.whoAmI, active = false };

                Call(connection, "ReceiveRelay", NpcState(nurse, nurse.position + new Vector2(3000, 0)));
                Call(connection, "ReceiveRelay", Housing(nurse, 2));
                Call(host, "PumpConnection", actor);
                var observed = (NPC[])Get(host, "observedNpcs");
                Require(!observed[nurse.whoAmI].active, "distant initial 23/60 retains room facts without materializing the nurse");
                Call(connection, "ReceiveRelay", NpcState(nurse, nurse.position));
                Call(host, "PumpConnection", actor);
                var observedNurse = observed[nurse.whoAmI];
                Require(observedNurse.active && !observedNurse.homeless && observedNurse.homeTileX == nurse.homeTileX &&
                    observedNurse.homeTileY == nurse.homeTileY,
                    "same-generation near 23 restores the earlier distant actor-stream room with no second 60 or primary fallback");
                primaryNpcs[nurse.whoAmI] = nurse;

                int[] residentTypes = { NPCID.Guide, NPCID.Merchant, NPCID.ArmsDealer };
                for (int i = 0; i < residentTypes.Length; i++)
                {
                    var resident = new NPC();
                    resident.SetDefaults(residentTypes[i]);
                    resident.whoAmI = i + 1;
                    resident.active = true; resident.homeless = false;
                    resident.position = nurse.position + new Vector2(2800, 0);
                    resident.homeTileX = nurse.homeTileX + i + 1;
                    resident.homeTileY = nurse.homeTileY;
                    primaryNpcs[i + 1] = resident;
                }
                Call(connection, "ReceiveRelay", Housing(nurse, 1));
                Call(host, "PumpConnection", actor);
                Require(observedNurse.active && observedNurse.homeless && !nurse.homeless,
                    "ordered companion-only 60 updates its native NPC observation, without mutating the primary town table");
                Call(connection, "ReceiveRelay", Housing(nurse, 2));
                Call(host, "PumpConnection", actor);
                Require(!observedNurse.homeless && observedNurse.homeTileX == nurse.homeTileX && observedNurse.homeTileY == nurse.homeTileY,
                    "the later housing assignment updates this exact living generation");
                int expectedQuote;
                var previous = Call(host, "EnterNpcObservation");
                try
                {
                    for (int i = 0; i < 64; i++) NativeQuickItemChecks.BeginWorldStep();
                    var center = body.Center.ToTileCoordinates();
                    var loadedTile = Main.tile[center.X, center.Y];
                    Main.tile[center.X, center.Y] = null;
                    Require(Call(host, "TryCompanionNurse", actor).ToString() == "NotRun" &&
                        Main.tile[center.X, center.Y] == null &&
                        NativeRecoveryServiceChecks.Total(body) + NativeRecoveryServiceChecks.Total(human) == oldBalance,
                        "unknown terrain produces no bill and never materializes an empty tile");
                    Main.tile[center.X, center.Y] = loadedTile;
                    var nearSupport = new Point(198, 62);
                    var floor = Main.tile[nearSupport.X, nearSupport.Y];
                    floor.active(true); floor.type = TileID.Stone;
                    var nearFooting = CreateTerrainFooting(host, nearSupport);
                    Require(!ReadTerrainFooting(host, actor, nearFooting, out _, out bool exhausted) && !exhausted &&
                        Main.sectionManager.TileLoaded(nearSupport.X, nearSupport.Y) &&
                        GetOptional(nearFooting, "Awaiting") is Point firstGap && Netplay.GetSectionX(firstGap.X) == 1,
                        "a known support whose native body footprint crosses the missing section stays resumable");
                    Call(host, "RequestSharedTerrain");
                    using (var reader = new BinaryReader(humanPeer.GetStream(), System.Text.Encoding.UTF8, leaveOpen: true))
                    {
                        var terrain = reader.ReadBytes(reader.ReadUInt16() - 2);
                        Require(terrain.Length >= 9 && terrain[0] == 8 && Netplay.GetSectionX(BitConverter.ToInt32(terrain, 1)) == 1,
                            "actual shared primary request loads the neighbouring missing biome section even though the actor section is loaded");
                        var fartherFooting = CreateTerrainFooting(host, new Point(415, 62));
                        Require(!ReadTerrainFooting(host, actor, fartherFooting, out _, out exhausted) && !exhausted,
                            "other missing section also holds its original foot cursor");
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "RequestSharedTerrain");
                        terrain = reader.ReadBytes(reader.ReadUInt16() - 2);
                        Require(terrain.Length >= 9 && terrain[0] == 8 && Netplay.GetSectionX(BitConverter.ToInt32(terrain, 1)) == 2 &&
                            !Main.sectionManager.SectionLoaded(1, 0),
                            "the second real wire request proceeds while the first section still has no ACK");
                    }
                    VerifyFurnitureAcrossTerrain(host, actor, human, body);
                    Require(ReadTerrainFooting(host, actor, nearFooting, out Vector2 restoredFooting, out _) &&
                        restoredFooting.ToTileCoordinates() == nearSupport,
                        "the original common footing cursor offers the native support once its occupancy section arrives");
                    Main.sectionManager.SetSectionLoaded(2, 0);
                    Console.WriteLine("PASS original shared terrain wire: known support with missing body footprint, second section requested before the first reply, same foot cursor resumes.");
                    NativeQuickItemChecks.Until(() =>
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        return (bool)Call(host, "RefreshActorEnvironment", actor);
                    });
                    var originalSettings = body.currentShoppingSettings;
                    var hooks = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks", true);
                    using ((IDisposable)hooks.GetMethod("Enter", Flags).Invoke(null, new[] { actor, (object)body.Center, false, false }))
                    {
                        var observedTable = Main.npc;
                        var shop = new ShopHelper();
                        var withoutResidents = shop.GetShoppingSettings(body, nurse);
                        Main.npc = primaryNpcs;
                        try
                        {
                            body.currentShoppingSettings = shop.GetShoppingSettings(body, nurse);
                            Require(body.currentShoppingSettings.PriceAdjustment < 1.50f &&
                                body.currentShoppingSettings.PriceAdjustment != withoutResidents.PriceAdjustment,
                                "native housed nurse oracle counts nearby rooms even with the bodies outside interest");
                            expectedQuote = Main.GetNurseHealCost();
                        }
                        finally { Main.npc = observedTable; body.currentShoppingSettings = originalSettings; }
                    }
                    NativeCompanionSupplyChecks.SetNursePlayerCoins(host, actor, false);
                    Require(Call(host, "TryCompanionNurse", actor).ToString() == "Unpaid" &&
                        NativeRecoveryServiceChecks.Total(body) == 3 && NativeRecoveryServiceChecks.Total(human) == oldBalance - 3,
                        "connected owner wallet remains untouched when the live payment permission is off");
                    NativeCompanionSupplyChecks.SetNursePlayerCoins(host, actor, true);
                    for (int i = 0; i < 30; i++) NativeQuickItemChecks.BeginWorldStep();
                    Require(Call(host, "TryCompanionNurse", actor).ToString() == "Treated",
                        "loopback native nurse runs its normal split payment and effect consumers: " + GetOptional(host, "Feedback"));
                }
                finally { Call(host, "LeaveNpcObservation", previous); }
                Require(expectedQuote > 3 && NativeRecoveryServiceChecks.Total(body) == 0 &&
                    oldBalance - NativeRecoveryServiceChecks.Total(human) == expectedQuote,
                    "accepted 60 lowers the native quote; the owner supplies exactly the shortfall after the AI's first three copper");

                var actorChanged = Changed(oldActorCoins, ItemSignatures(body));
                var humanChanged = Changed(oldHumanCoins, ItemSignatures(human));
                Require(actorChanged.Contains(PlayerItemSlotID.Inventory0 + 50) && humanChanged.Contains(PlayerItemSlotID.Bank4_0 + 17),
                    "actual AI main coin and owner void change produce separate slot writes");
                Call(host, "Update", 0UL); // No companion window is open.
                Call(host, "Publish", actor);
                var humanFrames = Read(humanPeer.GetStream(), humanChanged, humanSlot, false);
                var actorFrames = Read(actorPeer.GetStream(), actorChanged, actorSlot, true);
                Require(actorFrames.Count(frame => frame[2] == 35) == 1 && actorFrames.All(frame => frame[2] != 66),
                    "AI healing emits the original visual 35 with no fabricated 66");
                const int ownerItemSlot = 32, bankItemSlot = 39;
                // Native nurse change can already occupy the human's last
                // Bank4 cell. The panel must leave that exact state alone.
                var ownerBankBeforeTransfer = human.bank4.item[bankItemSlot].Clone();
                StageVoidTransfer(host, actor, human, body, serverHuman, serverBody, ownerItemSlot, bankItemSlot);
                Require(!human.bank4.item[bankItemSlot].IsNetStateDifferent(ownerBankBeforeTransfer),
                    "the local panel transfer leaves the human's corresponding void cell unchanged");
                humanFrames.AddRange(Read(humanPeer.GetStream(), new HashSet<int> { PlayerItemSlotID.Inventory0 + ownerItemSlot },
                    humanSlot, false, human.inventory[ownerItemSlot]));
                actorFrames.AddRange(Read(actorPeer.GetStream(), new HashSet<int> { PlayerItemSlotID.Bank4_0 + bankItemSlot },
                    actorSlot, false, body.bank4.item[bankItemSlot]));
                actorFrames.Add(NativeCompanionFurnitureChecks.SendToServer(host, actor, actorPeer));
                VerifyPrimaryRoomHandoff(host, actor, human, nurse);
                var chat = NativeCompanionChatChecks.Attach(host);
                restoreChat = chat.Restore;
                chat.Remote.CompatibilityAdapter = false;
                var profile = (CompanionProfile)Get(actor, "Profile");
                void Follow()
                {
                    Require((bool)Call(host, "SetManualFollow", profile.OwnerId, profile.Id, true),
                        "the player's follow control releases any earlier task standby");
                }
                var beforePhone = body.position;
                Follow();
                var phoneRequest = UseShellphone(host, actor, body, actorPeer, chat.Remote, out var taskId, out var attemptId);

                Main.netMode = 2;
                Main.dedServ = true;
                Main.myPlayer = 255;
                Main.player = (Player[])primaryPlayers.Clone();
                Main.player[actorSlot] = serverBody;
                Main.player[humanSlot] = serverHuman;
                Netplay.Clients = new RemoteClient[256];
                for (int i = 0; i < 256; i++) Netplay.Clients[i] = new RemoteClient { Id = i, State = 10 };
                foreach (var frame in humanFrames) Apply(frame, humanSlot);
                foreach (var frame in actorFrames) Apply(frame, actorSlot);
                Require(serverBody.FindBuffIndex(BuffID.Clairvoyance) >= 0 && serverHuman.FindBuffIndex(BuffID.Clairvoyance) < 0,
                    "original server applies furniture buff 50 to its actor only");
                Console.WriteLine("PASS loaded furniture grants the actor's real buff and its original server 50 leaves the human unchanged.");

                Require(serverBody.statLife == body.statLife && serverBody.FindBuffIndex(BuffID.Poisoned) < 0 &&
                    serverHuman.statLife == human.statLife &&
                    NativeRecoveryServiceChecks.Total(serverBody) == NativeRecoveryServiceChecks.Total(body) &&
                    NativeRecoveryServiceChecks.Total(serverHuman) == NativeRecoveryServiceChecks.Total(human) &&
                    NativeRecoveryServiceChecks.Total(serverBody) + NativeRecoveryServiceChecks.Total(serverHuman) < oldBalance,
                    "original server decodes actor life/debuff and both native main/void balances");
                Require(serverHuman.inventory[ownerItemSlot].IsAir,
                    "original server consumes the real owner's packet5 debit from the main inventory");
                Require(serverBody.bank4.item[bankItemSlot].type == ItemID.Wood && serverBody.bank4.item[bankItemSlot].stack == 7,
                    "original server consumes the real AI's Wood×7 packet5 into its last actual Bank4 slot");
                Require(!serverHuman.bank4.item[bankItemSlot].IsNetStateDifferent(ownerBankBeforeTransfer),
                    "original server keeps the human's corresponding Bank4 cell at its post-nurse value");
                var linkedServerPlayers = Main.player;
                VerifyShellphoneResponse(host, actor, primaryPlayers, body, human, serverBody, actorPeer, humanPeer, humanClient, phoneRequest);
                object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
                void SettleLateStay(Guid task, Guid attempt, bool revoked)
                {
                    Main.netMode = 1; Main.dedServ = false; Main.myPlayer = humanSlot; Main.player = primaryPlayers;
                    NativeQuickItemChecks.Until(() =>
                    {
                        Call(host, "PumpConnection", actor);
                        return GetOptional(Get(actor, "Supplies"), "ChatTeleportPending") == null;
                    });
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", actor);
                    Call(host, "Control", actor);
                    var settled = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task);
                    var arrival = settled.Attempts.Single(row => row.Operation == "return_to_spawn");
                    Require(arrival.AttemptId == attempt && arrival.Issued && arrival.State == "succeeded" &&
                        arrival.Detail.Contains("已传送到世界出生点"),
                        "the late original arrival updates the same attributed attempt: " + arrival.Detail);
                    var standby = settled.Attempts.Where(row => row.Operation == "stand_by").ToArray();
                    bool effectiveFollow = (bool)Get(Get(actor, "Behavior"), "EffectiveFollow");
                    bool savedFollow = ((CompanionProfile)Get(actor, "Profile")).Behavior.Follow;
                    Require((revoked ? settled.State == "cancelled" && standby.Length == 0 :
                            settled.State == "succeeded" && standby.Length == 1 && standby[0].State == "succeeded") &&
                        effectiveFollow == revoked && savedFollow,
                        "the late arrival honors existing standby authority or preserves the latest manual control: " + settled.Detail);
                    Console.WriteLine("PHONE settled task=" + task.ToString("N") + " attempt=" + attempt.ToString("N") +
                        " state=" + settled.State + " standby=" + standby.Length + " manualOverride=" + revoked +
                        " effectiveFollow=" + effectiveFollow + " savedFollow=" + savedFollow);
                }
                SettleLateStay(taskId, attemptId, revoked: false);

                body.position = beforePhone;
                Follow();
                var supersededRequest = UseShellphone(host, actor, body, actorPeer, chat.Remote,
                    out var supersededTask, out var supersededAttempt, expectedRecovery: "队友在抵达处等候");
                var manual = ((CompanionProfile)Get(actor, "Profile")).Behavior;
                manual.AttackEnabled = !manual.AttackEnabled;
                Require((bool)Call(host, "SetBehavior", profile.Id, manual), "manual behavior supersedes the settled model order");
                Main.netMode = 2; Main.dedServ = true; Main.myPlayer = 255; Main.player = linkedServerPlayers;
                VerifyShellphoneResponse(host, actor, primaryPlayers, body, human, serverBody, actorPeer, humanPeer, humanClient,
                    supersededRequest, activateClients: false);
                SettleLateStay(supersededTask, supersededAttempt, revoked: true);

                LlmRequest recovered = null;
                chat.Remote.Reply = request =>
                {
                    recovered = request;
                    return Task.FromResult(new LlmTurn("看到了原版传送结果。", Array.Empty<LlmToolCall>(), "{}"));
                };
                SendChat(host, profile, "几点前的手机传送完成了吗？");
                NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return !(bool)Get(View(), "IsRunning"); });
                Require(recovered?.Messages.Last().Text.Contains("已传送到世界出生点") == true &&
                    recovered.Messages.Last().Text.Contains("待命指令已失效"),
                    "next explicit player message includes the second late arrival and its revoked stay");
                Console.WriteLine("PASS chat Shellphone original 154/73/154, server 65 and ACK after model finish, preserved stay, manual override, and next-user recovery.");
                Console.WriteLine("PASS split nurse actual owner and AI TCP send streams -> original server 5/16/35/50; no 66; pre-admitted links.");
                Console.WriteLine("PASS panel void transfer uses separate original TCP player-slot 5 send and receive, with no chest 32.");
            }
            finally
            {
                fixtureWorld.UniqueId = originalWorldId;
                restoreChat?.Invoke();
                Main.player = primaryPlayers;
                Array.Copy(originalNpcSlots, primaryNpcs, originalNpcSlots.Length);
                Main.npc = primaryNpcs;
                Main.tile = originalTiles; Main.sectionManager = originalSections;
                Main.maxTilesX = originalTilesX; Main.maxTilesY = originalTilesY;
                Main.maxSectionsX = originalSectionsX; Main.maxSectionsY = originalSectionsY;
                Main.rightWorld = originalRightWorld;
                activeTimes.SetValue(null, previousTimes);
                body.position = originalBodyPosition; nurse.position = originalNursePosition;
                human.position = originalHumanPosition;
                nurse.homeTileX = originalHomeX; nurse.homeTileY = originalHomeY;
                Main.myPlayer = local;
                Main.netMode = mode;
                Main.dedServ = dedicated;
                Netplay.Clients = primaryClients;
                NetMessage.buffer = priorBuffers;
                Netplay.Connection.Socket = priorSocket;
                Netplay.Connection.State = priorState;
                Set(host, "ownerArchivePrimary", oldArchivePrimary);
                Set(host, "ownerArchiveSocket", oldArchiveSocket);
                Set(actor, "Connection", priorActorConnection);
                if (connection != null) ((IDisposable)connection).Dispose();
                humanPeer?.Dispose();
                humanClient?.Dispose();
                actorPeer?.Dispose();
                listener.Stop();
                if (Harmony.GetPatchInfo(send)?.Prefixes.Any(patch => patch.owner == outlets.Id) != true)
                    outlets.Patch(send, prefix: new HarmonyMethod(typeof(NativeQuickItemChecks), "NoNetwork"));
            }
        }

        private static object CreateTerrainFooting(object host, Point support)
        {
            var type = host.GetType().GetNestedType("ArrivalSearch", Flags);
            var cursor = Activator.CreateInstance(type, nonPublic: true);
            Set(cursor, "X", support.X);
            Set(cursor, "Y", support.Y);
            Set(cursor, "PreferredFooting", support);
            return cursor;
        }

        private static bool ReadTerrainFooting(object host, object actor, object cursor, out Vector2 feet, out bool exhausted)
        {
            // This direct probe skips Control/Update, which normally grant the
            // actor its work slice. If the other role owns this frame, the
            // next simulated step gives the real round-robin its turn.
            Call(host, "EnsureTaskSearchFrame");
            if (!(bool)Call(host, "HasTaskSearchGrant", actor))
            {
                NativeQuickItemChecks.BeginWorldStep();
                Call(host, "EnsureTaskSearchFrame");
                if (!(bool)Call(host, "HasTaskSearchGrant", actor))
                    throw new InvalidOperationException("Terrain footing fixture did not receive the tested actor's search grant.");
            }
            // Supply uses centred feet. Pass every optional argument because reflection
            // cannot omit the construction edge, survey or half-step options.
            var inputs = new[] { actor, cursor, (object)Vector2.Zero, false, null, false, null, false };
            bool found = (bool)host.GetType().GetMethod("FindTaskFooting", Flags).Invoke(host, inputs);
            feet = (Vector2)inputs[2];
            exhausted = (bool)inputs[3];
            return found;
        }

        private static void VerifyFurnitureAcrossTerrain(object host, object actor, Player human, Player body)
        {
            const int floor = 62;
            var chosen = new Point(199, floor - 1);
            for (int x = 198; x <= 200; x++)
                for (int y = floor - 2; y < floor; y++)
                {
                    var tile = Main.tile[x, y];
                    tile.active(true);
                    tile.type = TileID.Benches;
                    tile.frameX = (short)((x - 198) * 18);
                    tile.frameY = (short)((y - floor + 2) * 18);
                }
            Require(PlayerSittingHelper.GetSittingTargetInfo(body, chosen.X, chosen.Y, out _, out Vector2 pose, out _, out _),
                "native sofa has an actual seat and crosses the unreceived section");
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var before = body.Bottom;
            var oldSeats = Main.sittingManager;
            var oldHand = (Selection: body.selectedItemState, Animation: body.itemAnimation, UseTime: body.itemTime,
                ReuseDelay: body.reuseDelay, Reuse: body.pendingItemReuse, Channel: body.channel, Released: body.releaseUseItem);
            Guid taskId = Guid.Empty;
            try
            {
                Main.sittingManager = new AnchoredEntitiesCollection();
                body.Bottom = pose;
                // The previous nurse/hand stages share this body but do not
                // run their full Player.Update tail in this loopback fixture.
                // Start the separate service from an ordinarily idle hand.
                body.selectedItemState = new Player.SelectedItemState(body);
                body.itemAnimation = body.itemTime = body.reuseDelay = 0;
                body.pendingItemReuse = body.channel = false;
                body.releaseUseItem = true;
                var anchor = Call(host, "CaptureTaskSendAnchor", human);
                var observation = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "observe_tiles",
                    new Dictionary<string, object> { ["around"] = "companion", ["radius"] = 3, ["tile_type"] = (int)TileID.Benches }, anchor);
                Require(observation.State == "succeeded", "ordinary tile observation accepts the original known side of the sofa");
                var targets = (IDictionary)Get(actor, "TaskTiles");
                string selected = targets.Keys.Cast<string>().Single(key => (Point)Get(targets[key], "Point") == chosen);
                var step = new CompanionTaskStep("use_furniture", new Dictionary<string, object>
                    { ["action"] = "sit", ["target"] = selected });
                var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "在跨节区沙发上坐下", new[] { step }, anchor, Guid.NewGuid());
                taskId = task.TaskId;
                Require(task.State == "accepted", "actual nested world service is admitted");
                Call(host, "PumpTask", actor);
                task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, taskId);
                Require(task.State == "waiting" && task.Detail.Contains("多格结构") && !body.sitting.isSitting && !Main.sectionManager.SectionLoaded(1, 0),
                    "the service keeps its already admitted task and waits for the rest of the original sofa: " + task.State + "/" + task.Detail);
                Main.sectionManager.SetSectionLoaded(1, 0);
                for (int tick = 0; tick < 8 && task.IsActive; tick++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", actor);
                    task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, taskId);
                }
                Require(task.TaskId == taskId && task.State == "succeeded" && body.sitting.isSitting && body.Bottom == pose,
                    $"the same admitted service physically sits in the sofa after receipt of its original structure: " +
                    $"{task.State}/{task.Detail} sitting={body.sitting.isSitting} pose={body.Bottom}/{pose}");
                Console.WriteLine("PASS original nested world service retains its observed sofa and task through missing section, then sits at its native pose.");
            }
            finally
            {
                if (taskId != Guid.Empty) Call(host, "StopTask", profile.OwnerId, profile.Id, taskId);
                body.sitting.SitUp(body, multiplayerBroadcast: false);
                Main.sittingManager = oldSeats;
                body.Bottom = before;
                body.selectedItemState = oldHand.Selection;
                body.itemAnimation = oldHand.Animation;
                body.itemTime = oldHand.UseTime;
                body.reuseDelay = oldHand.ReuseDelay;
                body.pendingItemReuse = oldHand.Reuse;
                body.channel = oldHand.Channel;
                body.releaseUseItem = oldHand.Released;
            }
        }

        private static void SendChat(object host, CompanionProfile profile, string message)
        {
            var args = new object[] { profile.OwnerId, profile.Id, message, null };
            Require((bool)Call(host, "SendChat", args), "socket fixture chat admitted: " + args[3]);
        }

        private static byte[][] UseShellphone(object host, object actor, Player body, TcpClient peer,
            NativeCompanionChatChecks.Transport transport, out Guid taskId, out Guid attemptId, string expectedRecovery = null)
        {
            const int slot = 35, otherModeSlot = 36;
            const string message = "用背包里的贝壳手机传送到世界出生点，到达后等我。";
            var originalItem = body.inventory[slot];
            var originalOtherMode = body.inventory[otherModeSlot];
            try
            {
                body.inventory[slot] = new Item(ItemID.ShellphoneSpawn);
                body.inventory[otherModeSlot] = new Item(ItemID.ShellphoneOcean);
                var profile = (CompanionProfile)Get(actor, "Profile");
                Require((bool)Call(host, "CanUseItemOnce", new object[] { profile.Id, CompanionInventoryArea.Inventory, slot, null }),
                    "actual Shellphone accepts world-spawn mode in multiplayer: " + Get(host, "Feedback"));
                object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
                CompanionTaskSnapshot TaskView(Guid? id = null) =>
                    (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, id);
                NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return (bool)Get(View(), "CanSend"); });
                Require((bool)Get(View(), "CanAct"), "the socket fixture actor accepts game actions: " + Get(View(), "ActionReason"));
                Guid prior = TaskView()?.TaskId ?? Guid.Empty;
                LlmToolCall PhoneCall(int form) => new LlmToolCall("native-use-phone", "start_local_task", "{}",
                    new Dictionary<string, object>
                    {
                        ["steps"] = new object[]
                        {
                            new Dictionary<string, object>
                            {
                                ["operation"] = "return_to_spawn", ["arguments"] = new Dictionary<string, object>
                                { ["destination"] = "world", ["item_type"] = form }
                            },
                            new Dictionary<string, object> { ["operation"] = "stand_by" }
                        }
                    });
                LlmTurn Acknowledge() => new LlmTurn("等待原版传送结果。", Array.Empty<LlmToolCall>(), "{}");
                void RejectPhone(string words, int proposedForm, string reason, string receiptText = null)
                {
                    LlmToolResult denied = null;
                    transport.Reply = exchange =>
                    {
                        if (exchange.Tools.Any(tool => tool.Name == "interpret_player_request"))
                            return Task.FromResult(NativeCompanionChatChecks.SemanticGrant(words, "return_to_spawn", "stand_by"));
                        if (exchange.Messages.Last().Results?.Any(result => result.Id == "fixture-player-meaning") == true)
                            return Task.FromResult(new LlmTurn("", new[] { PhoneCall(proposedForm) }, "{}"));
                        denied = exchange.Messages.Last().Results.Single();
                        return Task.FromResult(Acknowledge());
                    };
                    SendChat(host, profile, words);
                    NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return !(bool)Get(View(), "IsRunning"); });
                    Require(denied?.IsError == true && (receiptText == null || denied.Output.Contains(receiptText)) &&
                        (TaskView()?.TaskId ?? Guid.Empty) == prior &&
                        GetOptional(Get(actor, "Supplies"), "Once") == null &&
                        body.inventory[slot].type == ItemID.ShellphoneSpawn &&
                        body.inventory[otherModeSlot].type == ItemID.ShellphoneOcean, reason);
                    Console.WriteLine("PHONE " + reason);
                }
                if (expectedRecovery == null)
                {
                    RejectPhone(message, ItemID.ShellphoneOcean, "competing ocean form is refused before admission");
                    RejectPhone("用我的背包里的贝壳手机传送到世界出生点，到达后等我。",
                        ItemID.ShellphoneSpawn, "explicit player inventory is refused before admission", "你指定的是玩家自己的背包");
                }
                LlmToolResult receipt = null;
                int replies = 0;
                transport.Reply = exchange =>
                {
                    LlmToolCall call;
                    switch (++replies)
                    {
                        case 1:
                            Require(expectedRecovery == null || exchange.Messages.Last().Text.Contains(expectedRecovery),
                                "next explicit player turn receives the first late arrival and confirmed stay");
                            Require(exchange.Tools.Any(tool => tool.Name == "find_game") &&
                                exchange.Tools.Any(tool => tool.Name == "interpret_player_request") &&
                                !exchange.Tools.Any(tool => tool.Name == "start_local_task"), "initial exchange exposes only read and meaning tools");
                            call = new LlmToolCall("native-find-phone", "find_game", "{}", new Dictionary<string, object>
                            {
                                ["kind"] = "tool", ["operation"] = "query_inventory",
                                ["arguments"] = new Dictionary<string, object> { ["offset"] = slot }
                            });
                            return Task.FromResult(new LlmTurn("", NativeCompanionChatChecks.SemanticGrant(message, "return_to_spawn", "stand_by")
                                .ToolCalls.Concat(new[] { call }).ToArray(), "{}"));
                        case 2:
                            Require(exchange.Tools.Any(tool => tool.Name == "start_local_task"), "the later exchange offers native submission");
                            string row = exchange.Messages.Last().Results.Single(result => result.Id == "native-find-phone").Output.Split('\n')[0];
                            Require(row.Contains("世界出生点") && row.Contains("source="), "original shellphone form was observed");
                            call = PhoneCall(ItemID.ShellphoneSpawn);
                            break;
                        default:
                            receipt = exchange.Messages.Last().Results.Single();
                            return Task.FromResult(Acknowledge());
                    }
                    return Task.FromResult(new LlmTurn("", new[] { call }, "{}"));
                };
                SendChat(host, profile, message);
                CompanionTaskSnapshot accepted = null;
                NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "PumpChat");
                    accepted = TaskView();
                    return !(bool)Get(View(), "IsRunning");
                });
                Require(accepted != null && accepted.TaskId != prior && accepted.State == "accepted",
                    "the public tools admit this new commission: exchanges=" + replies + " receipt=" + receipt?.Output +
                    " status=" + Get(View(), "Status"));
                taskId = accepted.TaskId;
                Require(accepted.StepCount == 2 && accepted.Attempts.Count == 0 &&
                    GetOptional(Get(actor, "Supplies"), "Once") == null, "chat admission precedes native hand scheduling");
                Console.WriteLine("PHONE accepted task=" + taskId.ToString("N") + " steps=2 handQueued=False");
                for (int i = 0; i < 115; i++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", actor);
                    Call(host, "Control", actor);
                    body.ItemCheck();
                }
                var stream = peer.GetStream();
                var before = NativeCompanionTeamChecks.ReadKind(stream, 154);
                var request = NativeCompanionTeamChecks.ReadKind(stream, 73);
                var after = NativeCompanionTeamChecks.ReadKind(stream, 154);
                Require(request.Length == 4 && request[3] == 3 && body.inventory[slot].type == ItemID.ShellphoneSpawn,
                    "the original current-mode phone requests only world spawn on the companion TCP connection");
                // Retain the native frame at the server until the chat action
                // has timed out locally. The real server then processes it.
                for (int i = 0; i < 370; i++) NativeQuickItemChecks.BeginWorldStep();
                Call(host, "Control", actor);
                var pending = TaskView(taskId);
                var nativeAttempt = pending.Attempts.Single(row => row.Operation == "return_to_spawn");
                attemptId = nativeAttempt.AttemptId;
                Require(receipt != null && !receipt.IsError && receipt.Output.Contains(taskId.ToString("N")) && replies == 3 &&
                    nativeAttempt.Issued && nativeAttempt.State == "unconfirmed" &&
                    pending.Attempts.All(row => row.Operation != "stand_by") &&
                    (Guid)Get(actor, "TaskControlId") != taskId &&
                    ((CompanionProfile)Get(actor, "Profile")).Behavior.Follow,
                    "model admission finishes independently of the submitted native attempt awaiting its server: " + pending.Detail);
                Console.WriteLine("PHONE late task=" + taskId.ToString("N") + " attempt=" + attemptId.ToString("N") +
                    " state=" + nativeAttempt.State + " issued=True standby=False");
                return new[] { before, request, after };
            }
            finally
            {
                body.inventory[slot] = originalItem;
                body.inventory[otherModeSlot] = originalOtherMode;
            }
        }

        private static void VerifyShellphoneResponse(object host, object actor, Player[] primaryPlayers, Player body, Player human,
            Player serverBody, TcpClient actorPeer, TcpClient humanPeer, TcpClient humanClient, byte[][] request,
            bool activateClients = true)
        {
            int slot = body.whoAmI;
            var serverPlayers = Main.player;
            var serverClients = Netplay.Clients;
            var before = body.position;
            var humanBefore = human.position;
            // This server represents two clients already present in a loaded
            // region. Give its real section tracker the same finite world as
            // its tile array before Shellphone_Spawn calls CheckSection.
            var active = new uint[Main.maxSectionsX + 1, Main.maxSectionsY + 1];
            for (int x = 0; x < active.GetLength(0); x++) for (int y = 0; y < active.GetLength(1); y++) active[x,y] = Main.GameUpdateCount;
            AccessTools.Field(typeof(ActiveSections), "LastActiveTime").SetValue(null, active);
            foreach (var pair in new[] { Tuple.Create(slot, actorPeer), Tuple.Create(human.whoAmI, humanPeer) })
            {
                var client = serverClients[pair.Item1];
                if (activateClients) client.Activate(new TcpSocket(pair.Item2));
                NetMessage.buffer[pair.Item1].broadcast = true;
                for (int x = 0; x < client.TileSections.GetLength(0); x++)
                    for (int y = 0; y < client.TileSections.GetLength(1); y++)
                    { client.TileSections[x, y] = true; client.TileSectionsCheckTime[x, y] = Main.GameUpdateCount; }
            }
            serverBody.position = before;
            foreach (byte[] frame in request) Apply(frame, slot);
            var destination = serverBody.position;
            Require(destination != before && serverBody.unacknowledgedTeleports == 1,
                "actual server executes 73 on the socket owner and starts its original teleport acknowledgment");
            var primaryCopy = NativeCompanionTeamChecks.ReadKind(humanClient.GetStream(), 65);
            Main.netMode = 1; Main.dedServ = false; Main.myPlayer = human.whoAmI; Main.player = primaryPlayers;
            Apply(primaryCopy, 256);
            Require(body.position == before, "the primary broadcast leaves the actor's own teleport consumer in charge");
            NativeQuickItemChecks.Until(() => { Call(host, "PumpConnection", actor); return body.position == destination; });
            var ack = NativeCompanionTeamChecks.ReadKind(actorPeer.GetStream(), 65);
            Require((ack[3] & 3) == 3 && BitConverter.ToInt16(ack, 4) == slot &&
                human.position == humanBefore && Main.myPlayer == human.whoAmI,
                "the companion applies its one actual 65 and sends the native confirmation on its own TCP connection");
            Main.netMode = 2; Main.dedServ = true; Main.myPlayer = 255; Main.player = serverPlayers;
            Apply(ack, slot);
            Require(serverBody.position == destination && serverBody.unacknowledgedTeleports == 0,
                "the original server retires this actor's position lock after its mode-3 acknowledgment");
            Console.WriteLine("PASS current-mode Shellphone actual TCP 73 -> original server teleport -> primary and companion 65 -> original actor ACK; server and actor agree.");
        }

        private static void StageVoidTransfer(object host, object actor, Player human, Player body,
            Player serverHuman, Player serverBody, int sourceSlot, int targetSlot)
        {
            var id = ((CompanionProfile)Get(actor, "Profile")).Id;
            var area = CompanionInventoryArea.VoidVault;
            var topLeft = body.Center.ToTileCoordinates();
            for (int column = 0; column < 3; column++)
                for (int row = 0; row < 3; row++)
                {
                    var tile = Main.tile[topLeft.X + column, topLeft.Y + row];
                    tile.type = 491;
                    tile.frameX = (short)(column * 18);
                    tile.frameY = (short)(row * 18);
                    tile.active(true);
                }
            human.inventory[sourceSlot] = new Item(ItemID.Wood) { stack = 7 };
            serverHuman.inventory[sourceSlot] = human.inventory[sourceSlot].Clone();
            body.bank4.item[targetSlot] = new Item();
            serverBody.bank4.item[targetSlot] = new Item();
            Require((bool)Call(host, "OpenStorage", id, area),
                "the loaded nearby native void vault provides the actual actor bank: " + GetOptional(host, "Feedback"));
            var gestureType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            var left = Enum.Parse(gestureType, "Left");
            Require((bool)Call(host, "ItemGesture", id, true, CompanionInventoryArea.Inventory, sourceSlot, left) &&
                (bool)Call(host, "ItemGesture", id, false, area, targetSlot, left) &&
                human.inventory[sourceSlot].IsAir && body.bank4.item[targetSlot].stack == 7,
                "the real panel transaction debits owner inventory and writes the actor's actual Bank4 array");
            Call(host, "SetItemStorage", id, CompanionInventoryArea.Inventory);
        }

        private static void VerifyPrimaryRoomHandoff(object host, object actor, Player human, NPC nurse)
        {
            // Give the original primary MessageBuffer this same native
            // generation before arranging a primary observation takeover.
            Apply(NpcState(nurse, nurse.position), 256);
            var native = Main.npc[nurse.whoAmI];
            var lease = ((IDictionary)Get(host, "npcSources"))[nurse.whoAmI];
            Call(host, "RetireLease", lease, actor);
            human.Center = native.Center;
            Call(host, "FlushSourceRequests");
            Apply(Housing(nurse, 1), 256);
            var observed = (NPC[])Get(host, "observedNpcs");
            Require(native.homeless && !observed[nurse.whoAmI].homeless,
                "real primary 60 changes the native room while the observation lease still waits at its barrier");
            Require((bool)Call(host, "PrimaryPingReceived"), "primary observation's outstanding ordered barrier is accepted");
            Apply(NpcState(nurse, nurse.position), 256);
            var previous = Call(host, "EnterNpcObservation");
            try
            {
                var reentered = observed[nurse.whoAmI];
                var settings = (ShoppingSettings)Call(host, "NurseShoppingSettings", actor, reentered);
                Require(reentered.homeless && settings.PriceAdjustment == 1.50f,
                    "same-generation primary takeover replays the explicit intervening 60, including the actual homeless price");
            }
            finally { Call(host, "LeaveNpcObservation", previous); }
        }

        private static byte[] NpcState(NPC npc, Vector2 position)
        {
            return Frame(writer =>
            {
                var anchor = position + NPCID.Sets.SyncAnchor[npc.type] * npc.Size;
                writer.Write((byte)23); writer.Write((byte)npc.whoAmI); writer.Write((byte)1);
                writer.Write(anchor.X); writer.Write(anchor.Y); writer.Write(0f); writer.Write(0f);
                writer.Write((ushort)0); writer.Write((byte)128); writer.Write((byte)8); writer.Write((short)npc.netID);
            });
        }

        private static byte[] Housing(NPC nurse, byte houseStatus)
        {
            return Frame(writer =>
            {
                writer.Write((byte)60); writer.Write((short)nurse.whoAmI); writer.Write((short)nurse.homeTileX);
                writer.Write((short)nurse.homeTileY); writer.Write(houseStatus);
            });
        }

        private static byte[] Frame(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((ushort)0);
                write(writer);
                writer.Seek(0, SeekOrigin.Begin);
                writer.Write((ushort)stream.Length);
                return stream.ToArray();
            }
        }

        private static Player Replica(Player source)
        {
            var body = new Player { whoAmI = source.whoAmI, active = true, statLife = source.statLife, statLifeMax = source.statLifeMax };
            for (int i = 0; i < 54; i++) body.inventory[i] = source.inventory[i].Clone();
            for (int i = 0; i < 40; i++) body.bank4.item[i] = source.bank4.item[i].Clone();
            Array.Copy(source.buffType, body.buffType, source.buffType.Length);
            Array.Copy(source.buffTime, body.buffTime, source.buffTime.Length);
            return body;
        }

        private static void PrepareInitialPublication(object actor, Player body)
        {
            var slots = (int[])Get(actor, "NetworkSlotIds");
            var original = slots.Select(slot => new PlayerItemSlotID.SlotReference(body, slot).Item).ToArray();
            Set(actor, "SyncType", original.Select(item => item.type).ToArray());
            Set(actor, "SyncStack", original.Select(item => item.stack).ToArray());
            Set(actor, "SyncPrefix", original.Select(item => (int)item.prefix).ToArray());
            Set(actor, "SyncFavorite", original.Select(item => item.favorited).ToArray());
            Set(actor, "SyncBuffType", (int[])body.buffType.Clone());
            Set(actor, "SyncBuffTime", (int[])body.buffTime.Clone());
        }

        private static void ClearCoins(Player body)
        {
            foreach (var item in body.inventory.Concat(body.bank.item).Concat(body.bank2.item).Concat(body.bank3.item).Concat(body.bank4.item))
                if (item.IsACoin) item.TurnToAir();
        }

        private static Dictionary<int, int> ItemSignatures(Player body)
        {
            var sig = new Dictionary<int, int>();
            for (int i = 0; i < 54; i++) sig[PlayerItemSlotID.Inventory0 + i] = CoinSignature(body.inventory[i]);
            for (int i = 0; i < 40; i++) sig[PlayerItemSlotID.Bank4_0 + i] = CoinSignature(body.bank4.item[i]);
            return sig;
        }
        private static int CoinSignature(Item item) { return item.IsACoin ? item.type * 10000 + item.stack : 0; }
        private static HashSet<int> Changed(Dictionary<int, int> before, Dictionary<int, int> after)
        { return new HashSet<int>(before.Keys.Where(slot => before[slot] != after[slot])); }

        private static List<byte[]> Read(NetworkStream stream, HashSet<int> slots, int sender, bool expectActorStatus, Item expectedItem = null)
        {
            var frames = new List<byte[]>();
            var remaining = new HashSet<int>(slots);
            bool life = false, buffs = false, heal = false;
            using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                while (remaining.Count > 0 || expectActorStatus && !(life && buffs && heal))
                {
                    int length = reader.ReadUInt16();
                    Require(length >= 3, "real TCP frame length");
                    var frame = reader.ReadBytes(length - 2);
                    Require(frame.Length == length - 2, "real TCP frame bytes");
                    switch (frame[0])
                    {
                        case 5:
                            // A periodic publication could have queued the
                            // same slot before the manual transaction wrote it.
                            if (expectedItem == null || frame.Length == 10 &&
                                BitConverter.ToInt16(frame, 4) == expectedItem.stack && frame[6] == expectedItem.prefix &&
                                BitConverter.ToInt16(frame, 7) == expectedItem.type && ((frame[9] & 1) != 0) == expectedItem.favorited)
                                remaining.Remove(frame[2] | frame[3] << 8);
                            break;
                        case 16: life = true; break;
                        case 32: throw new InvalidOperationException("unexpected world chest packet on personal storage stream");
                        case 35: heal = true; break;
                        case 50: buffs = true; break;
                        case 66: throw new InvalidOperationException("unexpected nonvisual healing 66");
                        default: continue;
                    }
                    Require(frame[1] == sender, "wallet and status packet use original sender identity");
                    var withHeader = new byte[length];
                    withHeader[0] = (byte)length;
                    withHeader[1] = (byte)(length >> 8);
                    Buffer.BlockCopy(frame, 0, withHeader, 2, frame.Length);
                    frames.Add(withHeader);
                }
            }
            return frames;
        }

        private static void Apply(byte[] frame, int sender)
        {
            var buffer = new MessageBuffer { whoAmI = sender };
            Buffer.BlockCopy(frame, 2, buffer.readBuffer, 0, frame.Length - 2);
            buffer.ResetReader();
            buffer.GetData(0, frame.Length - 2, out _);
        }
    }
}
