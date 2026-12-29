using System;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFacilityFollowChecks
    {
        // Withhold the guest's real switch packet: no local echo, replay or
        // false arrival. An unrelated confirmed pylon remains available.
        internal static void DelayedPad(object host, object profiles, Player human)
        {
            PadRecall(host, profiles, human, false);
            PadRecall(host, profiles, human, true);
        }

        private static int MirrorUse(object host, NativeCompanionVerticalFollowChecks.Scenario run)
        {
            const int slot = 38;
            var actor = run.Actor;
            var profile = (CompanionProfile)Get(actor, "Profile");
            var priorBehavior = Get(actor, "Behavior");
            var priorConnection = Get(actor, "Connection");
            var generation = (long)Get(actor, "Generation");
            Require(run.Body.inventory[slot].IsAir, "mirror uses an empty isolated bag slot");
            run.Body.inventory[slot] = new Item(ItemID.MagicMirror);
            Require((bool)Call(host, "UseItemOnce", profile.Id, CompanionInventoryArea.Inventory, slot),
                "the ordinary item command admits a real magic mirror: " + Get(host, "Feedback"));
            int frames = 0;
            while (frames < 100 && ReferenceEquals(priorBehavior, Get(actor, "Behavior")))
            {
                run.StepOwner(Vector2.Zero);
                ++frames;
            }
            Require(!ReferenceEquals(priorBehavior, Get(actor, "Behavior")) &&
                ReferenceEquals(priorConnection, Get(actor, "Connection")) && ReferenceEquals(run.Body, Get(actor, "Body")) &&
                (long)Get(actor, "Generation") == generation && Math.Abs(run.Body.Center.X - Main.spawnTileX * 16) < 36,
                "a real mirror spawn replaces the navigator without changing the actor, connection or generation");
            return frames;
        }

        private static void PadRecall(object host, object profiles, Player human, bool inFlight)
        {
            const int start = 83, end = 106, floor = 73, row = floor - 4;
            var oldPylons = Main.PylonSystem;
            var oldSections = Main.sectionManager;
            var oldBuffer = NetMessage.buffer[256];
            var oldServer = Netplay.Connection;
            var oldGuide = Main.npc[0];
            var oldMerchant = Main.npc[1];
            double oldSurface = Main.worldSurface;
            var relay = new Harmony("JueMingR.Tests.DelayedPadReceipt");
            try
            {
                if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null)
                    NetManager.Instance.Register<NetTeleportPylonModule>();
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = row - 12;
                Main.sectionManager = new WorldSections(1, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                NetMessage.buffer[256] = new MessageBuffer { whoAmI = 256 };
                Netplay.Connection = new RemoteServer { Socket = new CombatSocket(), State = 10 };
                relay.Patch(AccessTools.Method(host.GetType(), "SubmitMobility"),
                    prefix: new HarmonyMethod(typeof(NativeCompanionFacilityFollowChecks), nameof(BeginPylonRelay)),
                    postfix: new HarmonyMethod(typeof(NativeCompanionFacilityFollowChecks), nameof(EndPylonRelay)));
                using (var run = new NativeCompanionVerticalFollowChecks.Scenario(host, profiles, human,
                    inFlight ? "wire-active" : "wire-guest", (start - 5) * 16, floor, () =>
                    {
                        // Keep the actor on the original bank through timeout.
                        // A one-tile wire chase is impassable to a player; the
                        // circuit itself must not cross another active tile.
                        PadCircuit(start, end, floor);
                        for (int y = floor - 24; y < floor; ++y)
                            if (y != 69) TileAt(87, y, TileID.Stone);
                    }))
                {
                    var body = run.Body;
                    human.Bottom = new Vector2((end + 12) * 16, floor * 16);
                    var mobility = Get(run.Actor, "Mobility");
                    int sends = 0, controls = 0;
                    bool ordered = true, currentPosition = false;
                    void Record(byte[] bytes)
                    {
                        if (bytes.Length >= 7 && bytes[2] == MessageID.HitSwitch)
                        {
                            ++sends;
                            ordered &= currentPosition && BitConverter.ToInt16(bytes, 3) == start && BitConverter.ToInt16(bytes, 5) == 70;
                        }
                        // 1.4.6.2 message 13 carries four control bytes and
                        // the selected slot before the actual position.
                        currentPosition = bytes.Length >= 17 && bytes[2] == MessageID.PlayerControls && bytes[3] == body.whoAmI &&
                            BitConverter.ToSingle(bytes, 9) == body.position.X && BitConverter.ToSingle(bytes, 13) == body.position.Y;
                        if (currentPosition) controls++;
                    }
                    var type = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionConnection", true);
                    var connection = (IDisposable)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new object[] { (Action<byte[]>)Record, (Action)(() => { }) }, null);
                    var previous = GetOptional(run.Actor, "Connection");
                    try
                    {
                        delayedPylonActor = run.Actor;
                        Set(run.Actor, "Connection", connection);
                        int sent = -1, rejected = -1;
                        for (int tick = 0; tick < 400 && (sent < 0 || tick - sent <= 210); ++tick)
                        {
                            run.StepOwner(Vector2.Zero);
                            if (sends > 0 && sent < 0) sent = tick;
                            if (inFlight && sent >= 0) break;
                            if (sent >= 0 && rejected < 0 && Get(mobility, "Action").ToString() == "Teleporter" &&
                                Get(mobility, "Result").ToString() == "Rejected") rejected = tick;
                            Require(body.Right.X <= 87 * 16 && Main.tile[start, 70].frameY == 0 && !body.dead,
                                "the guest cannot consume an unacknowledged switch locally");
                        }
                        Console.WriteLine($"WIRE GUEST controls={controls} sends={sends} ordered={ordered} sent={sent} rejected={rejected} feet={body.Bottom}");
                        Require(controls > 0 && ordered && sends == 1 && sent >= 0 &&
                            (inFlight ? Get(mobility, "Result").ToString() == "Started" : rejected - sent >= 120),
                            "the same actor publishes its position immediately before one original switch request and waits for its timeout");
                        Vector2 exit = (Vector2)Get(mobility, "ExpectedExit");
                        int mirror = MirrorUse(host, run);
                        for (int i = 0; i < 220; i++) run.StepOwner(Vector2.Zero);
                        Console.WriteLine($"WIRE RECALL pending={inFlight} mirror={mirror} sends={sends} feet={body.Bottom}");
                        Require(sends == 1 && Main.tile[start, 70].frameY == 0 && body.Right.X <= 87 * 16 &&
                            (bool)Call(mobility, "AmbiguousPadExit", exit),
                            "same-generation recall must not reopen a pending or timed-out switch");
                        if (inFlight)
                        {
                            long before = (long)Get(run.Actor, "Generation");
                            body.KillMe(PlayerDeathReason.ByCustomReason("isolated generation renewal"), 999, 0);
                            Call(host, "ObserveDeath", run.Actor);
                            Require(body.dead && (long)Get(run.Actor, "Generation") != before &&
                                !(bool)Call(mobility, "AmbiguousPadExit", exit),
                                "a real death renews the actor generation without stale switch restrictions");
                            Console.WriteLine("WIRE RECALL renewed=true");
                            return;
                        }
                    }
                    finally
                    {
                        delayedPylonActor = null;
                        Set(run.Actor, "Connection", previous);
                        connection.Dispose();
                    }

                    PlacePylon(start - 4, row, TeleportPylonType.Victory);
                    PlacePylon(end + 2, row, TeleportPylonType.Underground);
                    Main.npc[0] = PylonResident(NPCID.Guide, 0, end + 6, floor);
                    Main.npc[1] = PylonResident(NPCID.Merchant, 1, end + 7, floor);
                    int arrived = -1;
                    for (int tick = 0; tick < 320; ++tick)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (body.Center.X > end * 16 && Get(mobility, "Action").ToString() == "Pylon" &&
                            Get(mobility, "Result").ToString() == "Completed") { arrived = tick; break; }
                    }
                    Console.WriteLine($"WIRE GUEST nextPylon={arrived} feet={body.Bottom} signal={Main.tile[start, 70].frameY}");
                    Require(arrived >= 0 && Main.tile[start, 70].frameY == 0,
                        "a missing guest switch receipt must not veto a different native pylon for this same actor");
                    CheckSourceSection(host, body, row);
                }
            }
            finally
            {
                relay.UnpatchAll(relay.Id);
                NetMessage.buffer[256] = oldBuffer;
                Netplay.Connection = oldServer;
                Main.PylonSystem = oldPylons;
                Main.sectionManager = oldSections;
                Main.worldSurface = oldSurface;
                Main.npc[0] = oldGuide;
                Main.npc[1] = oldMerchant;
            }
        }

        // Both towers and the actor are visible in the first section.
        // Only the rainforest needed by the named source is in section 1.
        private static void CheckSourceSection(object host, Player body, int row)
        {
            var tiles = Main.tile;
            int width = Main.maxTilesX, mode = Main.netMode;
            float right = Main.rightWorld;
            var sections = Main.sectionManager;
            var source = new Point(149, row);
            try
            {
                Main.maxTilesX = 260;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.tile = new Tile[Main.maxTilesX, Main.maxTilesY];
                for (int x = 0; x < Main.maxTilesX; ++x)
                    for (int y = 0; y < Main.maxTilesY; ++y)
                        Main.tile[x, y] = x < width ? tiles[x, y] : new Tile();
                PlacePylon(source.X, row, TeleportPylonType.Jungle);
                for (int x = 200; x < 220; ++x)
                    for (int y = row; y < row + 24; ++y) TileAt(x, y, TileID.JungleGrass);
                Main.sectionManager = new WorldSections(2, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                Main.sectionManager.SetSectionLoaded(0, 1);
                Main.netMode = 1;
                var missing = AccessTools.Method(host.GetType(), "MissingPylonBiome", new[] { typeof(Player), typeof(Point) });
                var admission = AccessTools.Method(host.GetType(), "PylonSourceAdmitted");
                var args = new object[] { body, source };
                var dependency = missing.Invoke(null, args);
                Require(dependency is Point cell && cell.X == 200 && !(bool)admission.Invoke(null, args),
                    "a visible source cannot use biome tiles from a missing section even if the tile array has values");
                Main.sectionManager.SetSectionLoaded(1, 0);
                Main.sectionManager.SetSectionLoaded(1, 1);
                Require(missing.Invoke(null, args) == null && (bool)admission.Invoke(null, args),
                    "the same overlapping source becomes eligible after its real scene section loads");
                Console.WriteLine($"PYLON OVERLAP source={source} dependency={dependency} loaded=admitted");
            }
            finally
            {
                Main.netMode = mode;
                Main.sectionManager = sections;
                Main.tile = tiles;
                Main.maxTilesX = width;
                Main.rightWorld = right;
            }
        }
    }
}
