using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Terraria.Net.Sockets;
using System.Threading;
using JueMingR.Features.Landmarks;
using JueMingR.Platform.Settings;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeLandmarkChecks
    {
        private static void Wait(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.ElapsedMilliseconds < 5000) Thread.Sleep(2);
            Require(condition(), "landmark work settled within test timeout");
        }
        private static void Read(object controls)
        {
            Wait(() => { Call(controls, "Update"); return !(bool)Get(controls, "Reading"); });
            Require((bool)Get(controls, "Visible") && (bool)Get(controls, "Available"), "reading completes with controls available");
        }

        internal static void Run(object host, string root)
        {
            var settings = new LandmarkPreferenceCodec();
            Require(settings.Decode(settings.Encode(21)) == 21 && LandmarkPreferenceCodec.Default == 15, "master off and all categories initially selected");
            var controls = Get(host, "Landmarks");
            Wait(() => (bool)Get(controls, "Available"));
            var file = Main.ActiveWorldFileData;
            var id = file.UniqueId;
            string document = Path.Combine(root, "JueMingRData", "records", "landmarks", "local", id.ToString("N") + ".json");
            var tile = Main.tile;
            var npcs = Main.npc;
            bool costs = Program.ProductionConfiguration != "Release";
            try
            {
                Main.tile = new Tile[256, 128];
                Main.npc = new NPC[Main.maxNPCs + 1];
                for (int x = 25; x < 45; x++) for (int y = 65; y < 73; y++)
                {
                    var liquid = Main.tile[x, y] = new Tile { liquid = 255 }; liquid.liquidType(3);
                }
                for (int i = 0; i < 120; i++) Call(controls, "Update");
                Require(!(bool)Get(controls, "Enabled") && !File.Exists(document + ".lock") &&
                    (!costs || (long)Get(controls, "Reads") == 0 && (long)Get(controls, "NpcSamples") == 0), "disabled path neither opens records nor samples NPCs");
                Require((bool)Call(controls, "SetEnabled", true) && (bool)Get(controls, "Reading") &&
                    !(bool)Call(controls, "SetEnabled", false), "gray read gate rejects duplicate commands");
                Read(controls);
                Require((string)Call(controls, "TakeFeedback") == "地标读取完成", "completion reaches existing local text outlet");
                var terrain = (LandmarkBox[])Get(controls, "Terrain");
                var estimates = (LandmarkBox[])Get(controls, "Pillars");
                Require(terrain.Length == 1 && terrain[0].Left == 25 && estimates.Length == 4 && estimates[0].Estimated, "shimmer and estimate");
                Require((bool)Call(controls, "Toggle", LandmarkKind.Lake), "independent map filter");
                var pillar = Main.npc[0] = new NPC { active = true, type = 517, Center = new Vector2(480f, 720f) };
                for (int i = 0; i < 6; i++) Call(controls, "Update");
                var actual = (LandmarkBox[])Get(controls, "Pillars");
                Require(actual.Length == 1 && actual[0].NpcType == 517 && actual[0].Left == 21 && !actual[0].Estimated, "real NPC supersedes projections");
                long saves = costs ? (long)Get(controls, "Saves") : 0;
                for (int i = 0; i < 120; i++)
                {
                    pillar.position.Y += (i % 2 == 0 ? 16 : -16); Call(controls, "Update");
                }
                Require(!costs || (long)Get(controls, "Saves") == saves, "no oscillation saves");
                pillar.active = false;
                for (int i = 0; i < 6; i++) Call(controls, "Update");
                long steps = costs ? (long)Get(controls, "ScanSteps") : 0;
                Call(controls, "End");
                Read(controls);
                Require((!costs || (long)Get(controls, "ScanSteps") == steps) && ((LandmarkBox[])Get(controls, "Pillars"))[0].NpcType == 517 &&
                    !(bool)Call(controls, "IsShown", LandmarkKind.Lake), "validated cache, switches and defeated tower survive reentry");
                var codec = new LandmarkCodec(id, 256, 128);
                var bytes = File.ReadAllBytes(document);
                Require(codec.Decode(bytes).Active == 0, "defeat durably closes live occupancy");
                bool mismatch = false;
                try { new LandmarkCodec(Guid.NewGuid(), 256, 128).Decode(bytes); }
                catch (PreferenceFormatException) { mismatch = true; }
                Require(mismatch, "reject cross-world record");
                BusyPillar(host, controls, document, false);
                BusyPillar(host, controls, document, true);
                PartialRead(host, controls, document, codec);
                Read(controls);

                file.UniqueId = Guid.NewGuid();
                Require(!(bool)Get(controls, "Visible"), "GUID changed in place invalidates old geometry immediately");
                Call(controls, "Update"); file.UniqueId = id;
                Main.tile = new Tile[256, 128];
                Read(controls);
                Require(((LandmarkBox[])Get(controls, "Terrain")).Length == 0 && (!costs || (long)Get(controls, "ScanSteps") > steps), "late read ignored and missing liquid invalidates cache");
                Require((bool)Call(controls, "SetEnabled", false), "disable after reading");
                Call(Get(controls, "io"), "Stop", 5000);
                var incompatible = Encoding.UTF8.GetString(bytes).Replace("\"version\":1", "\"version\":2");
                File.WriteAllText(document, incompatible, new UTF8Encoding(false));
                Call(controls, "SetEnabled", true); Read(controls);
                Call(controls, "TakeFeedback");
                Require(((string)Call(controls, "TakeFeedback")).Contains("更新") && File.ReadAllText(document) == incompatible, "future version protected with actionable warning");
                Call(controls, "SetEnabled", false);
                Main.tile = null;
                Call(controls, "SetEnabled", true);
                Wait(() => { Call(controls, "Update"); return !(bool)Get(controls, "Reading"); });
                Require(!(bool)Get(controls, "Enabled") && (bool)Get(controls, "Available") &&
                    ((string)Call(controls, "TakeFeedback")).Contains("失败"), "failed terrain read unlocks retry");
                Call(controls, "TakeFeedback");
            }
            finally
            {
                Main.tile = tile; Main.npc = npcs; file.UniqueId = id;
            }
            Rounds();
            Console.WriteLine("PASS: landmark read gate, world isolation, bounded scan and persistence, lunar rounds.");
        }

        private static void BusyPillar(object host, object controls, string document, bool primary)
        {
            var world = Main.ActiveWorldFileData;
            var tiles = Main.tile; var npc = Main.npc[0];
            object io = Get(controls, "io");
            try
            {
                Call(host, "OnSessionEnded");
                var id = Guid.NewGuid();
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData { UniqueId = id };
                Main.maxTilesY = 320; Main.tile = new Tile[256, 320];
                Call(host, "OnSessionStarted");
                string path = Path.Combine(Path.GetDirectoryName(document), id.ToString("N") + ".json");
                var codec = new LandmarkCodec(id, 256, 320);
                Read(controls); Call(io, "Stop", 5000); Call(controls, "Update");
                void ExpectNotice(string expected)
                {
                    string actual = null;
                    Call(host, "TakeFeedback", (Action<string>)(message => actual = message));
                    Require(actual == expected, "landmark feedback at the real map outlet: " + actual);
                }
                ExpectNotice("地标读取完成");
                byte[] original = File.ReadAllBytes(path);
                Require(codec.Decode(original).Pillars.Length == 0, "start from terrain only");
                using (var held = new FileStream(primary ? path : path + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Main.npc[0] = new NPC { active = true, type = 517, Center = new Vector2(480, 210 * 16) };
                    for (int i = 0; i < 6; i++) Call(controls, "Update");
                    Call(io, "Stop", 5000);
                    var receipt = Get(Get(controls, "request"), "LastSave");
                    Require(Get(receipt, "Status").ToString() == "Busy" && GetOptional(receipt, "Write") == null,
                        "busy before write, primary=" + primary + ", receipt=" + Get(receipt, "Status"));
                    ExpectNotice("地标文件正被占用，最新位置尚未保存。");
                }
                Require(Convert.ToBase64String(original) == Convert.ToBase64String(File.ReadAllBytes(path)), "prior bytes unchanged before retry");
                for (int i = 0; i < 40; i++) Call(controls, "Update");
                Call(io, "Stop", 5000);
                var result = codec.Decode(File.ReadAllBytes(path));
                Require(result.Active == 1 && result.Pillars.Length == 1 && result.Pillars[0].Top == 196, "stationary tower retries without a second movement");

                using (var release = new ManualResetEventSlim(false))
                {
                    try
                    {
                        for (int i = 0; i < 8; i++)
                            Require((bool)Call(io, "Enqueue", (Action)(() => release.Wait(5000))), "bounded queue slot admitted");
                        Main.npc[0].active = false;
                        for (int i = 0; i < 6; i++) Call(controls, "Update");
                        Require((bool)Get(controls, "queueWarning"), "queue rejection retains defeat");
                        ExpectNotice("地标记录保存任务繁忙，最新位置尚未保存。");
                    }
                    finally { release.Set(); Call(io, "Stop", 5000); }
                }
                Call(controls, "Update"); Call(io, "Stop", 5000);
                Require(codec.Decode(File.ReadAllBytes(path)).Active == 0, "stationary defeat retried after queue capacity returned");
                ExpectNotice(null);
            }
            finally
            {
                Call(host, "OnSessionEnded"); Call(io, "Stop", 5000);
                Main.ActiveWorldFileData = world; Main.maxTilesY = 128; Main.tile = tiles; Main.npc[0] = npc;
                Call(host, "OnSessionStarted");
            }
            Read(controls);
        }

        private static void PartialRead(object host, object controls, string document, LandmarkCodec codec)
        {
            var world = Main.ActiveWorldFileData;
            var tiles = Main.tile;
            var sections = Main.sectionManager;
            bool hosting = Netplay.IsHostAndPlay;
            var socket = Netplay.Connection.Socket;
            var launch = Get(controls, "launch");
            Require(HarmonyLib.Harmony.GetPatchInfo(HarmonyLib.AccessTools.Method(typeof(Main), "HostAndPlay"))?.Owners
                .Contains("JueMingR.LandmarkLaunch") == true, "vanilla pre-launch prefix installed");
            try
            {
                Call(controls, "End");
                Main.netMode = 1; Netplay.IsHostAndPlay = true; Main.sectionManager = null;
                var loopback = (TcpSocket)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(TcpSocket));
                Set(loopback, "_remoteAddress", new Terraria.Net.TcpAddress(System.Net.IPAddress.Loopback, 7777));
                Netplay.Connection.Socket = loopback;
                // The actual pre-launch owner is exercised on a detached
                // synthetic world. Hold an exclusive writer for the entire
                // simulated session, including cache hit and re-enable.
                string source = Path.Combine(Path.GetDirectoryName(document), "synthetic.wld");
                var selected = new Terraria.IO.WorldFileData(source, false)
                    { UniqueId = Guid.NewGuid(), WorldSizeX = 20, WorldSizeY = 6 };
                File.WriteAllBytes(source, TerrainChecks.FileImage(selected.UniqueId, out _));
                Main.maxTilesX = 20; Main.maxTilesY = 6;
                Main.ActiveWorldFileData = selected;
                for (int i = 0; i < 2; i++)
                {
                    Call(launch, "Capture");
                    using (var writer = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                        for (int pass = 0; pass < 2; pass++)
                        {
                            Wait(() => { Call(controls, "Update"); return (bool)Get(controls, "ready"); });
                            Require(((LandmarkBox[])Get(controls, "Terrain")).Length == 1, "host uses only pre-launch snapshot");
                            var request = Get(controls, "request");
                            if (i == 1 && pass == 0) Require(ReferenceEquals(Get(request, "FromFile"), Get(Get(request, "Prior"), "Terrain")), "second launch validates cache");
                            Call(controls, "ResetReading");
                        }
                        Call(controls, "End");
                    }
                }
                Main.maxTilesX = 256; Main.maxTilesY = 128;
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData("", true) { UniqueId = world.UniqueId };
                Call(launch, "Capture");
                Main.npc[0] = new NPC { active = true, type = 422, Center = new Vector2(1600, 800) };
                Wait(() => { Call(controls, "Update"); return (bool)Get(controls, "ready"); });
                Require(((LandmarkBox[])Get(controls, "Terrain")).Length == 1 &&
                    ((string)Call(controls, "TakeFeedback")).Contains("已有记录"), "local host identifies unsynced historical terrain");
                Call(controls, "End");
                Call(Get(controls, "io"), "Stop", 5000);
                var saved = codec.Decode(File.ReadAllBytes(document));
                Require(saved.Terrain.Length == 1 && saved.Terrain[0].Left == 25 && saved.Pillars.Length == 2,
                    "cloud host persists confirmed towers without replacing complete terrain");
                Netplay.IsHostAndPlay = false;
                Main.ActiveWorldFileData = world;
                Main.npc[0].active = false;
                Wait(() => { Call(controls, "Update"); return (bool)Get(controls, "ready"); });
                Require((bool)Get(Get(controls, "request"), "Guest") &&
                    ((LandmarkBox[])Get(controls, "Pillars"))[0].Estimated, "guest ignores prior local file and history");
                Main.npc[0].active = true;
                for (int i = 0; i < 6; i++) Call(controls, "Update");
                Call(controls, "End");
                Main.npc[0].active = false;
                Wait(() => { Call(controls, "Update"); return (bool)Get(controls, "ready"); });
                Require(((LandmarkBox[])Get(controls, "Pillars"))[0].NpcType == 422 &&
                    codec.Decode(File.ReadAllBytes(document)).Pillars.Length == 2, "guest remembers only remote tower history");
                Call(controls, "End");

                Main.netMode = 0;
                Main.maxTilesX = 1024;
                Main.tile = new Tile[1024, 128];
                var id = Guid.NewGuid();
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData { UniqueId = id };
                Main.npc[0].active = true;
                Call(controls, "Update");
                Wait(() => (bool)Get(Get(controls, "request"), "Complete"));
                Call(controls, "Update");
                Require(!(bool)Get(controls, "ready") && GetOptional(controls, "scan") != null,
                    "world larger than a batch still scanning on exit");
                Call(host, "OnSessionEnded");
                Call(host, "OnSessionStarted");
                Main.npc[0].active = false;
                Read(controls);
                Require(((LandmarkBox[])Get(controls, "Pillars"))[0].NpcType == 422, "real map session restores pillar observed during scan");
                Call(host, "OnSessionEnded");
                Call(Get(controls, "io"), "Stop", 5000);
                var path = Path.Combine(Path.GetDirectoryName(document), id.ToString("N") + ".json");
                var interrupted = new LandmarkCodec(id, 1024, 128).Decode(File.ReadAllBytes(path));
                Require(interrupted.Pillars.Length == 1 && interrupted.Terrain.Length == 0, "last observed pillar survives unfinished scan");
            }
            finally
            {
                Main.ActiveWorldFileData = world; Main.sectionManager = sections; Main.netMode = 0;
                Netplay.Connection.Socket = socket; Netplay.IsHostAndPlay = hosting; Main.maxTilesX = 256; Main.maxTilesY = 128; Main.tile = tiles; Main.npc[0].active = false;
                Call(host, "OnSessionStarted");
            }
        }

        private static void Rounds()
        {
            var history = new PillarHistory(4200, 1200, 300, 500, false, false);
            Require(history.Display[0].Left == 740 && history.Display[3].Right == 3460 && history.Display[1].Top == 100, "vanilla horizontal envelope");
            history.Observe(517, 840, 210); history.Observe(507, 1680, 160); history.FinishSample(true);
            history.Observe(517, 840, 330); history.FinishSample(true);
            Require(history.Actual.Length == 2, "excavating below a pillar cannot clear the other");
            history.Observe(507, 1690, 160); history.FinishSample(true);
            Require(history.Actual.Length == 1 && history.Actual[0].Left == 1681, "new event clears previous exact coordinates");
            history.FinishSample(false);
            history.Observe(422, 2300, 100); history.FinishSample(false);
            Require(history.Actual.Length == 2, "temporary missing network packets do not erase towers");
        }
    }
}
