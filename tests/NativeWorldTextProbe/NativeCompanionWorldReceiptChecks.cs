using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionWorldReceiptChecks
    {
        internal static void RunSwitch(object host, Player human, Player body)
        {
            // The CPU fixture does not run Main.Initialize. Use the same
            // original wiring and frame initialization as a real world.
            Wiring.Initialize();
            Framing.Initialize();
            var actor = Call(host, "Owned", body);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var center = body.Center.ToTileCoordinates();
            var origin = new Point(center.X + 2, center.Y);
            var area = new Rectangle(origin.X - 7, origin.Y - 7, 15, 15);
            var previousTargets = GetOptional(actor, "TaskTiles");
            var oldConnection = GetOptional(actor, "Connection");
            bool oldReleased = body.releaseUseItem;
            var sent = new List<byte[]>();
            var connectionType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
            using (var connection = (IDisposable)Activator.CreateInstance(connectionType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { new Action<byte[]>(sent.Add), new Action(() => { }) }, null))
            using (var wire = new NativeWire(human.whoAmI, body.whoAmI, area))
            {
                Set(actor, "Connection", connection);
                body.releaseUseItem = true;
                CompanionTaskSnapshot Snapshot(Guid task) => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task);
                void Stage() => Call(host, "StageWorldTaskHand", actor, true);
                void Settle() => Call(host, "AfterWorldTaskHand", actor);
                void ExpireSwitch(Guid job, string endState = "unconfirmed")
                {
                    for (int i = 0; i < 151; i++) { NativeQuickItemChecks.BeginWorldStep(); Stage(); Settle(); }
                    var result = Snapshot(job);
                    Require(result.State == endState && result.Attempts.Single().State == "unconfirmed" &&
                        result.Attempts.Single().Completed == 0 && result.Attempts.Single().Issued && GetOptional(actor, "TaskWorldHand") == null,
                        "a submitted 59 ends without claiming authority or keeping a live hand: " + result.Detail);
                    Require(sent.Count == 1 && sent[0][2] == MessageID.HitSwitch && wire.FromPrimary().Length == 0,
                        "neither retries nor primary/actor 154s come from the switch, including after retirement");
                }
                CompanionTaskSnapshot Start(bool lever, Point click)
                {
                    Set(actor, "TaskTiles", null);
                    var anchor = Call(host, "CaptureTaskSendAnchor", human);
                    int tileType = lever ? TileID.Lever : TileID.Switches;
                    var known = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "observe_tiles",
                        new Dictionary<string, object> { ["around"] = "companion", ["radius"] = 5, ["tile_type"] = tileType }, anchor);
                    Require(known.Completed == (lever ? 4 : 1), "the real observation sees the switch footprint before the action");
                    var targets = (IDictionary)Get(actor, "TaskTiles");
                    string target = targets.Keys.Cast<string>().Single(key => (Point)Get(targets[key], "Point") == click);
                    var step = new CompanionTaskStep("world_use", new Dictionary<string, object> { ["action"] = "switch", ["target"] = target });
                    var job = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "原版开关回执验证", new[] { step }, anchor, Guid.NewGuid());
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", actor);
                    Require(GetOptional(actor, "TaskWorldHand") != null, "the admitted action reaches its ordinary native-hand stage: " + Snapshot(job.TaskId).Detail);
                    return job;
                }
                void AssertFrame(Tile[,] tiles, bool lever, bool on, string label)
                {
                    if (!lever)
                    {
                        var tile = tiles[origin.X, origin.Y];
                        Require(tile.active() && tile.type == TileID.Switches && tile.frameX == 0 && tile.frameY == (on ? 18 : 0), label);
                        return;
                    }
                    for (int x = 0; x < 2; x++)
                        for (int y = 0; y < 2; y++)
                        {
                            var tile = tiles[origin.X + x, origin.Y + y];
                            Require(tile.active() && tile.type == TileID.Lever && tile.frameX == x * 18 + (on ? 36 : 0) && tile.frameY == y * 18,
                                label + " lever corner " + x + "," + y);
                        }
                }
                void SetDevice(bool lever, bool on)
                {
                    wire.ResetTiles();
                    foreach (var tiles in new[] { wire.Client, wire.Authority })
                    {
                        int size = lever ? 2 : 1;
                        for (int x = 0; x < size; x++)
                        {
                            tiles[origin.X + x, origin.Y + size] = Solid(TileID.Stone);
                            for (int y = 0; y < size; y++)
                            {
                                var tile = Solid(lever ? TileID.Lever : TileID.Switches);
                                tile.frameX = (short)(lever ? x * 18 + (on ? 36 : 0) : 0);
                                tile.frameY = (short)(lever ? y * 18 : on ? 18 : 0);
                                tiles[origin.X + x, origin.Y + y] = tile;
                            }
                        }
                    }
                    sent.Clear();
                    wire.FromPrimary();
                }
                (Guid Task, byte[] Echo) SubmitOnline(bool lever, bool on, bool serverMissingTarget = false)
                {
                    Main.netMode = 1;
                    SetDevice(lever, on);
                    if (serverMissingTarget) wire.Authority[origin.X, origin.Y] = new Tile();
                    var click = lever ? new Point(origin.X + 1, origin.Y + 1) : origin;
                    var job = Start(lever, click);
                    Stage(); Stage();
                    AssertFrame(wire.Client, lever, on, "the actor's real 59 serialization leaves the shared frame untouched");
                    Require(sent.Count == 1 && sent[0][2] == MessageID.HitSwitch && wire.FromPrimary().Length == 0,
                        "exactly one native 59 went out, only on the actor connection");
                    byte[] echo = wire.ServerReceive(wire.Authority, wire.Actor, sent[0], wire.Primary).Single();
                    Require(echo[2] == MessageID.HitSwitch, "this original server sends only 59, without an authoritative target image");
                    if (serverMissingTarget)
                        Require(!wire.Authority[origin.X, origin.Y].active(), "the server truly has no switch and does not change the cell");
                    else AssertFrame(wire.Authority, lever, !on, "the real server decoder toggles each device frame exactly once");
                    return (job.TaskId, echo);
                }
                try
                {
                    Main.netMode = 0;
                    SetDevice(false, false);
                    var local = Start(false, origin);
                    Stage(); Stage(); Settle();
                    AssertFrame(wire.Client, false, true, "single-player task uses one native switch toggle");
                    Require(Snapshot(local.TaskId).Attempts.Single().Completed == 1 && sent.Count == 0 && wire.FromPrimary().Length == 0,
                        "single-player neither borrows network receipts nor repeats the click");

                    var sw = SubmitOnline(false, false);
                    wire.DecodePrimary(sw.Echo);
                    AssertFrame(wire.Client, false, true, "primary Switch and true server agree after one application");
                    ExpireSwitch(sw.Task);

                    var stale = SubmitOnline(false, false, serverMissingTarget: true);
                    Require(stale.Echo.SequenceEqual(sw.Echo), "original authority emits the same 59 even when there was no server switch to toggle");
                    wire.DecodePrimary(stale.Echo);
                    AssertFrame(wire.Client, false, true, "the stale primary sprite still flips exactly as in the genuinely applied case");
                    ExpireSwitch(stale.Task);

                    var lever = SubmitOnline(true, true);
                    wire.DecodePrimary(lever.Echo);
                    AssertFrame(wire.Client, true, false, "the native bottom-right Lever click toggles its complete footprint only once");
                    ExpireSwitch(lever.Task);

                    var retired = SubmitOnline(true, false);
                    Call(host, "StopTask", profile.OwnerId, profile.Id, (Guid?)retired.Task);
                    // A real other sender hits another quadrant after the stop.
                    byte[] competingRequest = wire.Serialize(() => NetMessage.SendData(MessageID.HitSwitch, number: origin.X, number2: origin.Y));
                    byte[] competingEcho = wire.ServerReceive(wire.Authority, wire.Other, competingRequest, wire.Primary).Single(frame => frame[2] == MessageID.HitSwitch);
                    wire.DecodePrimary(retired.Echo); wire.DecodePrimary(competingEcho);
                    AssertFrame(wire.Client, true, false, "both genuine broadcasts still reach the normal native consumer after retirement");
                    AssertFrame(wire.Authority, true, false, "the competing sender really changed the same authority footprint");
                    ExpireSwitch(retired.Task, endState: "cancelled");
                    Console.WriteLine("PASS original Switch/Lever send and primary decoding once; same 59 with stale server state remains unconfirmed, no task marker or retry.");
                }
                finally
                {
                    Call(host, "StopTask", profile.OwnerId, profile.Id, null);
                    Call(host, "RetireWorldHand", actor);
                    Set(actor, "TaskTiles", previousTargets);
                    Set(actor, "Connection", oldConnection);
                    body.releaseUseItem = oldReleased;
                }
            }
        }

        internal static void RunBlueprintAuthority(object context)
        {
            // The CPU shell skips Main.Initialize's framing-table setup.
            // The original 17/PlaceWall decoder needs it for SquareWallFrame.
            Framing.Initialize();
            const int x = 58, y = 45;
            using (var wire = new NativeWire(0, 1, new Rectangle(0, 0, 200, 150), fullSection: true))
            {
                byte[] Edit(int action, int value) => wire.Serialize(() => NetMessage.SendData(17, number: action, number2: x, number3: y, number4: value));
                byte[][] Server(byte[] request, int? sender = null) => wire.ServerReceive(wire.Authority, sender ?? wire.Actor, request, wire.Primary);
                bool IsTile(Tile[,] map, int offset, int type) => map[x, y + offset].active() && map[x, y + offset].type == type;
                bool Chair(Tile[,] map) => IsTile(map, -1, TileID.Chairs) && IsTile(map, 0, TileID.Chairs) &&
                    map[x, y - 1].frameX == map[x, y].frameX && map[x, y - 1].frameY == 0 && map[x, y].frameY == 18;
                void SameWeakReply(byte[][] yes, byte[][] no, int id, string area)
                {
                    Require(yes.Length == 1 && no.Length == 1 && yes[0][2] == id && no[0][2] == id && yes[0].SequenceEqual(no[0]),
                        area + " valid and rejected authority executions emit identical native bytes to the same loaded recipient");
                }

                byte[] stone = Edit(1, TileID.Stone);
                var stoneYes = Server(stone);
                Require(IsTile(wire.Authority, 0, TileID.Stone) && !wire.Client[x, y].active() && stoneYes.Length == 1 && stoneYes[0][2] == 17,
                    "ordinary stone succeeds on the independent server grid and emits only the native tile17 relay");
                wire.DecodePrimary(stoneYes[0]);
                Require(IsTile(wire.Client, 0, TileID.Stone), "real primary decode applies the ordinary block once");

                wire.ResetTiles();
                int chestSlot = Array.FindIndex(Main.chest, chest => chest == null);
                Require(chestSlot >= 0, "protected-block contrast has an unused chest slot");
                var protectedChest = Chest.CreateWorldChest(chestSlot, x, y);
                try
                {
                    protectedChest.item[0] = new Item(ItemID.Wood);
                    for (int dx = 0; dx < 2; dx++)
                    {
                        wire.Authority[x + dx, y + 2] = Solid(TileID.Stone);
                        for (int dy = 0; dy < 2; dy++)
                        {
                            var tile = Solid(TileID.Containers);
                            tile.frameX = (short)(dx * 18);
                            tile.frameY = (short)(dy * 18);
                            wire.Authority[x + dx, y + dy] = tile;
                        }
                    }
                    var stoneNo = Server(stone);
                    byte[] actualImage = stoneNo.Single(frame => frame[2] == 20);
                    Require(IsTile(wire.Authority, 0, TileID.Containers) && !stoneNo.Any(frame => frame[2] == 17),
                        "original occupied-chest protection refuses the same block request and sends a distinct true tile square");
                    wire.Client[x, y] = Solid(TileID.Stone); // The sender had locally predicted the ordinary placement.
                    wire.DecodePrimary(actualImage);
                    Require(IsTile(wire.Client, 0, TileID.Containers), "only the native protected-block response proves that this predicted tile was wrong");
                }
                finally { Chest.RemoveChest(chestSlot); }

                wire.ResetTiles();
                byte[] woodWall = Edit(3, WallID.Wood);
                var wallYes = Server(woodWall);
                Require(wire.Authority[x, y].wall == WallID.Wood && wire.Client[x, y].wall == 0, "native open-cell wall placement succeeds independently");
                wire.ResetTiles();
                byte[][] otherWall = Server(Edit(3, WallID.GrayBrick), wire.Other);
                Require(wire.Authority[x, y].wall == WallID.GrayBrick && otherWall.Single()[2] == 17, "a real competing sender wins the wall cell");
                var wallNo = Server(woodWall);
                Require(wire.Authority[x, y].wall == WallID.GrayBrick, "the same Wood Wall request cannot replace the competing occupied wall");
                SameWeakReply(wallYes, wallNo, 17, "wall17");
                foreach (byte[][] replies in new[] { wallYes, wallNo })
                {
                    wire.Client[x, y].wall = WallID.Wood;
                    wire.DecodePrimary(replies[0]);
                    Require(wire.Client[x, y].wall == WallID.Wood, "replaying either weak wall echo onto a prediction presents the same false positive");
                }

                wire.ResetTiles();
                var woodenChair = new Item(ItemID.WoodenChair);
                byte[] chairRequest = wire.Serialize(() => NetMessage.SendObjectPlacement(wire.Actor, x, y, woodenChair.createTile, woodenChair.placeStyle, 0, -1, -1));
                wire.Authority[x, y + 1] = Solid(TileID.Stone);
                var chairYes = Server(chairRequest);
                Require(Chair(wire.Authority) && !Chair(wire.Client), "native79 successfully places the independent complete wood chair with its actual anchor");
                wire.ResetTiles();
                var chairNo = Server(chairRequest); // The exact same request no longer has a valid floor anchor.
                Require(!IsTile(wire.Authority, 0, TileID.Chairs) && !IsTile(wire.Authority, -1, TileID.Chairs), "native79 rejects without the anchor");
                SameWeakReply(chairYes, chairNo, 79, "chair79");
                wire.Client[x, y + 1] = Solid(TileID.Stone);
                foreach (byte[][] replies in new[] { chairYes, chairNo })
                {
                    wire.Client[x, y - 1] = new Tile(); wire.Client[x, y] = new Tile();
                    wire.DecodePrimary(replies[0]);
                    Require(Chair(wire.Client), "the native primary replay makes the exact chair locally in both authority histories");
                }

                byte[] alreadyLoaded = wire.Serialize(() => NetMessage.SendData(159, number: Netplay.GetSectionX(x), number2: Netplay.GetSectionY(y)));
                Require(!Server(alreadyLoaded, wire.Primary).Any(frame => frame[2] == MessageID.TileSection),
                    "a real section request on this already-sent primary section does not refresh its authority image");
                const int fresh = 3;
                Netplay.Clients[fresh] = Program.CreateRemoteClient(fresh, 10, new CombatSocket());
                byte[][] firstSection = wire.ServerReceive(wire.Authority, fresh, alreadyLoaded, fresh);
                Require(firstSection.Count(frame => frame[2] == MessageID.TileSection) == 1,
                    "the same 159 to a new role produces a true first image; the already-sent stream was not reset");
                Console.WriteLine("PASS native authority counterexamples: ordinary block17 vs protected block20, identical wall17 and chair79 despite different authority states, 159 gives 10 only to the fresh receiver. Not a Blueprint completion pass.");
                RemovalReceipts(context,wire,x,y);
            }
        }

        private static void RemovalReceipts(object context, NativeWire wire, int x, int y)
        {
            var host = Get(context,"Blueprint");
            var items = Main.item;
            var actor = Main.player[wire.Actor]; var other = Main.player[wire.Other];
            WorldItem[] EmptyItems() => Enumerable.Range(0,items.Length).Select(i=>new WorldItem {whoAmI=i}).ToArray();
            wire.ResetTiles();
            try
            {
                Main.player[wire.Actor]=new Player {whoAmI=wire.Actor,active=true};
                Main.player[wire.Other]=new Player {whoAmI=wire.Other,active=true};
                NativeQuickItemChecks.Until(()=>{ Call(context,"UpdateRuntime"); return (bool)Get(host,"RedSceneReady"); });
                var map=(RedRegionMap)Get(host,"redMap");
                map.Replace(new[]{new BlueprintSpan(y,x,x+1)});
                ushort Pending() => (ushort)Call(host,"PendingTaskBuildLayers",x,y);
                void Predict()
                {
                    var args=new object[]{map.At(x,y),x,y,(ushort)0,null};
                    Require((bool)Call(host,"TryRedDemolition",args),"red cutter target available");
                    var attempt=Guid.NewGuid();
                    var proof=Call(host,"BindDemolitionPrediction",args[4],attempt,Main.player[wire.Actor]);
                    Require((bool)Call(host,"BeginTaskBuildNative",proof,attempt),"native cutter before-image");
                    Require(WorldGen.KillWire(x,y),"local native prediction");
                    Call(host,"EndTaskBuildNative",proof);
                    Require(Pending()==16,"a local cut cannot itself certify the red layer");
                }
                byte[][] DropFrames(int sender)
                {
                    var request=wire.Serialize(()=>NetMessage.SendData(17,number:6,number2:x,number3:y));
                    var clientItems=Main.item;
                    try
                    {
                        Main.item=EmptyItems();
                        return wire.ServerReceive(wire.Authority,sender,request,wire.Primary);
                    }
                    finally { Main.item=clientItems; }
                }
                foreach (int sender in new[]{wire.Other,wire.Actor})
                {
                    Main.item=EmptyItems();
                    wire.Client[x,y].wire(true); wire.Authority[x,y].wire(true);
                    Predict();
                    var reply=DropFrames(sender);
                    Require(!wire.Authority[x,y].wire() && reply.Any(f=>f[2]==21) && reply.Any(f=>f[2]==22),
                        "server wire drop and reservation, IDs="+String.Join(",",reply.Select(f=>f[2])));
                    foreach (var frame in reply)
                    {
                        wire.DecodePrimary(frame);
                        if (frame[2]==21) Require(Pending()==16,"birth without matching owner is insufficient");
                    }
                    if (sender==wire.Actor) Require(Pending()==0,"owned server birth and reservation release one wire");
                    else
                    {
                        Require(Pending()==16,"another player's drop and ordinary relay cannot certify our prediction");
                        wire.Authority[x,y].wire(true);
                        wire.DecodePrimary(wire.ServerSquare(x,y));
                        Require(Pending()==0 && wire.Client[x,y].wire(),"actual decoder correction releases the point for a new legal attempt");
                    }
                }
                foreach (ushort from in new ushort[]{TileID.Grass,TileID.GreenMoss})
                {
                    wire.Client[x,y]=Solid(from);wire.Authority[x,y]=Solid(from);
                    var args=new object[]{map.At(x,y),x,y,(ushort)0,null};
                    Require((bool)Call(host,"TryRedDemolition",args),"a fresh foreground pick is legal");
                    var attempt=Guid.NewGuid();
                    var proof=Call(host,"BindDemolitionPrediction",args[4],attempt,Main.player[wire.Actor]);
                    Require((bool)Call(host,"BeginTaskBuildNative",proof,attempt),"first pick before-image");
                    WorldGen.KillTile(x,y,fail:true);
                    Call(host,"EndTaskBuildNative",proof);
                    ushort expected=from==TileID.Grass ? TileID.Dirt : TileID.Stone;
                    Require(wire.Client[x,y].active() && wire.Client[x,y].type==expected && Pending()==1,
                        "stripping changes the real body but does not finish a cell");
                    wire.Client[x,y].wire(true);wire.Authority[x,y].wire(true);Main.item=EmptyItems();
                    var cut=new object[]{map.At(x,y),x,y,(ushort)1,null};
                    Require((bool)Call(host,"TryRedDemolition",cut),"an unavailable pick does not reserve a separate wire layer");
                    var cutAttempt=Guid.NewGuid();
                    var cutProof=Call(host,"BindDemolitionPrediction",cut[4],cutAttempt,Main.player[wire.Actor]);
                    Require((bool)Call(host,"BeginTaskBuildNative",cutProof,cutAttempt) && WorldGen.KillWire(x,y),
                        "the original cutter removes one co-located wire");
                    Call(host,"EndTaskBuildNative",cutProof);
                    Require(Pending()==17,"both independent layers are pending");
                    foreach(var frame in DropFrames(wire.Actor))wire.DecodePrimary(frame);
                    Require(Pending()==1 && !wire.Client[x,y].wire(),"the wire receipt does not clear the foreground guard");
                    wire.Client[x,y]=Solid(TileID.GrayBrick);
                    Require(!(bool)Call(host,"TryRedDemolition",args),"a foreign body cannot borrow a continuation");
                    wire.Client[x,y]=Solid(expected);
                    Require((bool)Call(host,"TryRedDemolition",args),"the stripped substrate can take another pick without a drop");
                    attempt=Guid.NewGuid();
                    proof=Call(host,"BindDemolitionPrediction",args[4],attempt,Main.player[wire.Actor]);
                    Require((bool)Call(host,"BeginTaskBuildNative",proof,attempt),"second pick rechecks the substrate at use");
                    WorldGen.KillTile(x,y);
                    Call(host,"EndTaskBuildNative",proof);
                    Require(!wire.Client[x,y].active() && Pending()==1,"prediction of empty substrate still waits for authority");
                    wire.DecodePrimary(wire.ServerSquare(x,y));
                    Require(wire.Client[x,y].active() && wire.Client[x,y].type==from && Pending()==0 &&
                        (bool)Call(host,"TryRedDemolition",args),"the contrary native image restores an ordinary legal first pick");
                }
                Console.WriteLine("PASS red cut authority: independent native wire, actor vs competitor 21+22, real tile20 correction and retry, grass and moss two-hit prediction");
            }
            finally { Main.player[wire.Actor]=actor; Main.player[wire.Other]=other; Main.item=items; }
        }

        private static Tile Solid(ushort type)
        {
            var tile = new Tile { type = type };
            tile.active(true);
            return tile;
        }

        // As in NativeBlueprintWiringZeroDebitChecks, server and client use
        // different Tile[,] owners. Capture real serializers, never synthesize
        // a favorable world image, and run both sides through MessageBuffer.
        internal sealed class NativeWire : IDisposable
        {
            private static NativeWire active;
            private readonly Harmony patch = new Harmony("JueMingR.Tests.NativeWorldReceiptWire");
            private readonly List<(int To, byte[] Frame)> received = new List<(int, byte[])>();
            private readonly Rectangle area;
            private readonly bool fullSection;
            private readonly Tile[,] originalTiles = Main.tile;
            private readonly int oldWidth = Main.maxTilesX, oldHeight = Main.maxTilesY;
            private readonly int oldSectionsX = Main.maxSectionsX, oldSectionsY = Main.maxSectionsY;
            private readonly WorldSections originalSections = Main.sectionManager;
            private readonly RemoteServer originalConnection = Netplay.Connection;
            private readonly RemoteClient[] originalClients = Netplay.Clients;
            private readonly MessageBuffer[] originalBuffers = NetMessage.buffer;
            private readonly int originalMode = Main.netMode, originalPlayer = Main.myPlayer;
            private readonly bool originalDedicated = Main.dedServ;
            internal readonly int Primary, Actor, Other;
            internal Tile[,] Client { get; private set; }
            internal Tile[,] Authority { get; private set; }

            internal NativeWire(int primary, int actor, Rectangle area, bool fullSection = false)
            {
                Primary = primary; Actor = actor; Other = Enumerable.Range(0, 8).First(i => i != primary && i != actor);
                this.area = area;
                this.fullSection = fullSection;
                Require(active == null && (fullSection || WorldGen.InWorld(area.Left, area.Top, 3) && WorldGen.InWorld(area.Right, area.Bottom, 3)),
                    "native world receipt fixture owns a fresh isolated tile area and capture");
                try
                {
                    if (fullSection)
                    {
                        // The micro-world alone cannot serialize an entire
                        // 200x150 section. Use complete grids for this oracle.
                        Main.maxTilesX = area.Width; Main.maxTilesY = area.Height;
                        Main.maxSectionsX = Main.maxSectionsY = 1;
                    }
                    active = this;
                    patch.Patch(AccessTools.Method(typeof(NetMessage), "SendPacket"), prefix: new HarmonyMethod(typeof(NativeWire), nameof(Capture))
                    { priority = Priority.First, before = new[] { "JueMingR.Tests.QuickItemOutlets" } });
                    Netplay.Connection = new RemoteServer { Socket = new CombatSocket(), State = 10 };
                    NetMessage.buffer = Enumerable.Range(0, 257).Select(i => new MessageBuffer { whoAmI = i }).ToArray();
                    Netplay.Clients = Enumerable.Range(0, 256).Select(i => new RemoteClient { Id = i }).ToArray();
                    foreach (int role in new[] { Primary, Actor, Other })
                    {
                        var client = Netplay.Clients[role] = Program.CreateRemoteClient(role, 10, new CombatSocket());
                        client.TileSections[Netplay.GetSectionX(area.Center.X), Netplay.GetSectionY(area.Center.Y)] = true;
                        NetMessage.buffer[role].broadcast = true;
                    }
                    Main.sectionManager = new WorldSections(Math.Max(2, Main.maxSectionsX), Math.Max(2, Main.maxSectionsY));
                    Main.sectionManager.SetAllSectionsLoaded();
                    Main.netMode = 1;
                    Main.myPlayer = Primary;
                    Main.dedServ = false;
                    ResetTiles();
                }
                catch { Dispose(); throw; }
            }

            internal void ResetTiles()
            {
                Client = fullSection ? new Tile[area.Width, area.Height] : (Tile[,])originalTiles.Clone();
                Authority = fullSection ? new Tile[area.Width, area.Height] : (Tile[,])originalTiles.Clone();
                for (int x = area.Left; x < area.Right; x++)
                    for (int y = area.Top; y < area.Bottom; y++)
                    { Client[x, y] = new Tile(); Authority[x, y] = new Tile(); }
                Main.tile = Client;
            }

            internal byte[] Serialize(Action send)
            {
                bool pending = Netplay.Connection.PendingTermination;
                Netplay.Connection.PendingTermination = true;
                try
                {
                    send();
                    byte[] data = NetMessage.buffer[256].writeBuffer;
                    return data.Take(BitConverter.ToUInt16(data, 0)).ToArray();
                }
                finally { Netplay.Connection.PendingTermination = pending; }
            }

            internal byte[][] FromPrimary()
            {
                var frames = received.Where(frame => frame.To == 256).Select(frame => frame.Frame).ToArray();
                received.Clear();
                return frames;
            }

            internal byte[][] ServerReceive(Tile[,] tiles, int sender, byte[] request, int recipient)
            {
                received.Clear();
                try
                {
                    Main.netMode = 2; Main.myPlayer = 255; Main.dedServ = true; Main.tile = tiles;
                    Decode(sender, request);
                    return received.Where(frame => frame.To == recipient).Select(frame => frame.Frame).ToArray();
                }
                finally { Main.tile = Client; Main.netMode = 1; Main.myPlayer = Primary; Main.dedServ = false; received.Clear(); }
            }

            internal void DecodePrimary(byte[] frame) => Decode(256, frame);

            internal byte[] ServerSquare(int x,int y)
            {
                received.Clear();
                try
                {
                    Main.netMode=2; Main.myPlayer=255; Main.dedServ=true; Main.tile=Authority;
                    NetMessage.SendTileSquare(Primary,x,y,1,1);
                    return received.Single(f=>f.To==Primary && f.Frame[2]==20).Frame;
                }
                finally { Main.tile=Client; Main.netMode=1; Main.myPlayer=Primary; Main.dedServ=false; received.Clear(); }
            }

            private static void Decode(int recipient, byte[] frame)
            {
                var reader = NetMessage.buffer[recipient];
                Buffer.BlockCopy(frame, 2, reader.readBuffer, 0, frame.Length - 2);
                reader.ResetReader();
                reader.GetData(0, frame.Length - 2, out int type);
                Require(type == frame[2], "original MessageBuffer decoded the captured frame " + frame[2]);
            }

            private static bool Capture(byte[] data, int remoteClient)
            {
                active.received.Add((remoteClient, data.Take(BitConverter.ToUInt16(data, 0)).ToArray()));
                return false;
            }

            public void Dispose()
            {
                patch.UnpatchAll(patch.Id);
                active = null;
                Main.tile = originalTiles; Main.sectionManager = originalSections;
                Main.maxTilesX = oldWidth; Main.maxTilesY = oldHeight;
                Main.maxSectionsX = oldSectionsX; Main.maxSectionsY = oldSectionsY;
                Main.netMode = originalMode; Main.myPlayer = originalPlayer; Main.dedServ = originalDedicated;
                Netplay.Connection = originalConnection; Netplay.Clients = originalClients; NetMessage.buffer = originalBuffers;
            }
        }
    }
}
