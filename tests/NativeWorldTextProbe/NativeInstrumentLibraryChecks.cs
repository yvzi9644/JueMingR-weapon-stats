using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Instruments;
using JueMingR.Infrastructure.Instruments;
using JueMingR.Platform.Instruments;
using Microsoft.Xna.Framework.Input;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentLibraryChecks
    {
        // One isolated event. No external music or note dispatch.
        internal static readonly byte[] Sample = Encoding.UTF8.GetBytes("曲名=测试\n类型=旋律\n1 - 0 0 |");
        internal static IInstrumentFile[] Files(params string[] paths) =>
            Array.ConvertAll(paths, path => (IInstrumentFile)new WindowsInstrumentFile(path));
        private static ManualResetEvent parsed, release;
        private static int parses, scans;
        private static void CountScan() => Interlocked.Increment(ref scans);
        // Count the worker's single dispatch into real storage. Patching
        // the native handle cleanup blocks would rewrite exception regions.
        internal static MethodInfo ScanDispatch => typeof(InstrumentLibraryWorker)
            .GetMethod("Scan", BindingFlags.Instance | BindingFlags.NonPublic);

        // Delay only publication, after the real parser has returned, to test
        // deletion past the parser's last cooperative cancellation check.
        private static void HoldResult()
        {
            Interlocked.Increment(ref parses);
            parsed.Set();
            if (!release.WaitOne(8000)) throw new TimeoutException();
        }

        internal static void Run(object context)
        {
            var library = Get(context, "InstrumentLibrary");
            var root = Path.Combine(Terraria.Program.SavePath, "lib-" + Path.GetRandomFileName());
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "文件名.TXT");
            File.WriteAllBytes(path, Sample);
            for (int i = 0; i < 120; i++) Call(library, "Poll");
            Require(GetOptional(library, "worker") == null, "cold instrument library does not open storage or create a worker");
            var hook = new Harmony("JueMingR.Tests.InstrumentResult");
            var scan = ScanDispatch;
            scans = 0;
            hook.Patch(scan, prefix: new HarmonyMethod(typeof(NativeInstrumentLibraryChecks), nameof(CountScan)));
            Call(library, "Open");
            Action wait = () => NativeQuickItemChecks.Until(() =>
            {
                Call(library, "Poll");
                return (bool)Get(library, "CanEdit");
            });
            wait();
            var worker = (InstrumentLibraryWorker)Get(library, "worker");
            Require(worker.Current.Entries.Count == 0, "isolated library starts empty");
            var target = typeof(InstrumentSong).GetMethod("Parse");
            var barrier = typeof(NativeInstrumentLibraryChecks).GetMethod(nameof(HoldResult), BindingFlags.NonPublic | BindingFlags.Static);
            parses = 0;
            using (parsed = new ManualResetEvent(false))
            using (release = new ManualResetEvent(false))
            {
                try
                {
                    hook.Patch(target, postfix: new HarmonyMethod(barrier));
                    Call(library, "ImportSelected", (object)Files(path));
                    Require(parsed.WaitOne(8000), "the real parser finishes before delayed publication");
                    wait();
                    var pending = worker.Current.Entries.Single();
                    Require(pending.Name == "文件名" && pending.Song == null && !(bool)Call(library, "Start", pending.Id),
                        "the unpublished song cannot start");
                    Require((bool)Call(library, "Delete", pending.Id), "delete an in-flight song");
                    release.Set();
                    wait();
                    Require(worker.Current.Entries.Count == 0 && !(bool)Call(library, "Start", pending.Id),
                        "late successful generation cannot restore a deleted entry");

                    parsed.Reset();
                    release.Reset();
                    Call(library, "ImportSelected", (object)Files(path));
                    Require(parsed.WaitOne(8000), "reimport accepted");
                    wait();
                    var song = worker.Current.Entries.Single();
                    Require(song.Id != pending.Id && (bool)Call(library, "Rename", song.Id, "改名"),
                        "new source id, rename accepted during generation");
                    release.Set();
                    wait();
                    var published = worker.Current.Entries.Single();
                    Require(published.Name == "改名" && published.Song?.Name == "测试" && published.Song.Versions.Count == 8,
                        "rename and background generation both survive");
                    for (int i = 0; i < 120; i++) { Call(library, "Open"); Call(library, "Poll"); }
                    Require(scans == 3 && parses == 2 && ReferenceEquals(published, worker.Current.Entries.Single()),
                        "one first scan, one scan and parse per import, none on 120 stable reopens");
                    bool inventory = Terraria.Main.playerInventory;
                    try
                    {
                        Terraria.Main.playerInventory = true;
                        Require(published.CanPlay && !(bool)Call(library, "Start", published.Id) &&
                            ((string)Get(library, "Message")).Contains("背包") && Terraria.Main.playerInventory &&
                            !(bool)Get(Get(library, "Player"), "Visible"), "no invisible queued use behind a native inventory");
                        Terraria.Main.playerInventory = false;
                        Call(library, "Poll");
                        Require(!((string)GetOptional(library, "Message") ?? "").Contains("关闭背包"),
                            "the start refusal retires with the native overlay");
                        CheckPlayingRefresh(library, worker, published, wait);
                    }
                    finally { Terraria.Main.playerInventory = inventory; }
                    Require((bool)Call(library, "Delete", worker.Current.Entries.Single().Id), "delete the ready song");
                    wait();
                }
                finally
                {
                    release.Set();
                    hook.Unpatch(scan, HarmonyPatchType.All, hook.Id);
                    hook.Unpatch(target, HarmonyPatchType.All, hook.Id);
                }
            }
            Require(File.ReadAllBytes(path).SequenceEqual(Sample), "rename and delete never modify the selected original");
            CheckLateSelection(library, path);
            NativeInstrumentCapacityChecks.Run(root, path, full => CheckFullPicker(library, full));
            NativeInstrumentRoutingChecks.Run(context);
            NativeInstrumentPanelChecks.Run(context);
            NativeInstrumentDirectoryChecks.Run(root, path);
            CheckStop(Path.Combine(root, "stop"), path);
        }

        private static void CheckPlayingRefresh(object library, InstrumentLibraryWorker worker, InstrumentEntry entry, Action wait)
        {
            // NativeQuickItemChecks constructs this host under its isolated
            // SavePath. Only touch the copy installed by this test.
            string installed = Path.Combine(Terraria.Program.SavePath, "composition");
            Require(Path.GetFullPath((string)Get(library, "gameDirectory")) == Path.GetFullPath(installed),
                "playback fixture is the isolated host");
            var player = Get(library, "Player");
            var file = Path.Combine(Scores(installed), "改名.txt");
            Require(File.ReadAllBytes(file).SequenceEqual(Sample) && (bool)Call(library, "Start", entry.Id),
                "confirmed filename and original text start a local player");
            try
            {
                // No ItemCheck is dispatched. Check the session and timeline,
                // including the case of an empty hand waiting for an instrument.
                var timeline = Get(player, "timeline");
                long imports = (long)Get(library, "ImportRevision");
                Call(library, "Refresh");
                wait();
                Require(scans == 4 && parses == 2 && ReferenceEquals(entry, worker.Current.Find(entry.Id)) &&
                    ReferenceEquals(timeline, Get(player, "timeline")), "refresh of unchanged content retains playback and work");
                File.WriteAllText(file, "曲名=新版\n类型=旋律\n2 - 0 0 |");
                Call(library, "Refresh");
                wait();
                NativeQuickItemChecks.Until(() => { Call(library, "Poll"); return worker.Current.Entries.Single().CanPlay; });
                Require(scans == 5 && parses == 3 && worker.Current.Find(entry.Id) == null &&
                    worker.Current.Entries.Single().Song.Name == "新版" && !(bool)Get(player, "Visible") &&
                    !(bool)Call(library, "Start", entry.Id) && (long)Get(library, "ImportRevision") == imports,
                    "refresh replaces edited content and retires its player without claiming an import");
            }
            finally { Call(player, "Stop"); }
        }

        // Exercise the host gate with the real full directory snapshot but
        // without an extra copy of all 512 files in the UI fixture.
        private static void CheckFullPicker(object library, InstrumentLibrarySnapshot full)
        {
            var prior = Get(library, "snapshot");
            var dialog = GetOptional(library, "dialog");
            var probe = new LateDialog();
            try
            {
                Set(library, "snapshot", full);
                Set(library, "dialog", probe);
                Require((bool)Get(library, "CanImport"), "the full-library action is reachable");
                Call(library, "Import");
                Require(probe.Id == Guid.Empty && (Guid)Get(library, "selection") == Guid.Empty &&
                    ((string)Get(library, "Message")).Contains("512"), "full library explains the limit without showing the picker");
            }
            finally { Set(library, "snapshot", prior); Set(library, "dialog", dialog); }
        }

        // Stand in for the native dialog only. A late selected result can
        // race RequestClose, so the real session check must still reject it.
        private sealed class LateDialog : IInstrumentFileDialog
        {
            internal Guid Id;
            internal long Session;
            internal IInstrumentFile[] Files;
            internal bool CloseRequested;
            public bool TryShow(Guid request, IntPtr owner, long generation)
            { Id = request; Session = generation; CloseRequested = false; return true; }
            public void RequestClose(Guid request) { CloseRequested = request == Id; }
            public void BeginStop() { }
            public bool TryTake(out Guid request, out long generation, out IReadOnlyList<IInstrumentFile> files, out string error)
            { request = Id; generation = Session; files = Files; error = null; return true; }
        }

        private static void CheckLateSelection(object library, string path)
        {
            var late = new LateDialog { Files = Files(path, path) };
            var prior = GetOptional(library, "dialog");
            var worker = (InstrumentLibraryWorker)Get(library, "worker");
            var input = Get(library, "Input");
            var world = Terraria.Main.ActiveWorldFileData;
            var player = Terraria.Main.LocalPlayer;
            long completed = worker.Current.Completed;
            long imports = (long)Get(library, "ImportRevision");
            void Neutral()
            {
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
            }
            void Show()
            {
                Neutral();
                Call(library, "Import");
                Require(late.Id != Guid.Empty && (Guid)Get(library, "selection") == late.Id &&
                    Get(input, "ExternalModalState").ToString() == "ModalOwned", "the real host acquires a picker lease");
            }
            try
            {
                Set(library, "dialog", late);
                Show();
                // PollOwners precedes Runtime.Update. The same character can
                // already be in another world with no generation change yet.
                Terraria.Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(world.Path, world.IsCloudSave)
                { UniqueId = Guid.NewGuid() };
                Require(ReferenceEquals(player, Terraria.Main.LocalPlayer) && (bool)Get(library, "Available") &&
                    (long)Get(library, "session") == late.Session, "the active player and previous generation still match");
                Call(library, "Poll");
                Require((Guid)Get(library, "selection") == Guid.Empty && !(bool)Get(library, "Saving") &&
                    worker.Current.Completed == completed && Get(input, "ExternalModalState").ToString() == "AwaitFocusedNeutral",
                    "early world replacement rejects a matching receipt but returns the modal lease");
                Call(library, "OnSessionEnded");
                Terraria.Main.ActiveWorldFileData = world;
                Call(library, "OnSessionStarted");
                Show();
                Call(library, "OnSessionEnded");
                Call(library, "OnSessionStarted");
                Call(library, "Poll");
                Require(late.CloseRequested && (Guid)Get(library, "selection") == Guid.Empty &&
                    !(bool)Get(library, "Saving") && worker.Current.Completed == completed &&
                    (long)Get(library, "ImportRevision") == imports,
                    "session exit closes a live selection and its late receipt cannot enqueue an import");
                using (var reading = new ManualResetEvent(false))
                using (var releaseRead = new ManualResetEvent(false))
                {
                    late.Files = new IInstrumentFile[] { new SlowSource { Reading = reading, Release = releaseRead, Path = path } };
                    Show();
                    try
                    {
                        Call(library, "Poll");
                        Require(reading.WaitOne(8000), "accepted import spans the session change");
                        Call(library, "OnSessionEnded");
                        Call(library, "OnSessionStarted");
                    }
                    finally { releaseRead.Set(); }
                    NativeQuickItemChecks.Until(() => { Call(library, "Poll"); return !(bool)Get(library, "Saving"); });
                }
                Call(library, "Poll");
                Require(worker.Current.Completed == completed + 1 && worker.Current.Entries.Count == 1 &&
                    (long)Get(library, "ImportRevision") == imports + 1 && GetOptional(library, "Message") == null &&
                    (bool)Call(library, "Delete", worker.Current.Entries[0].Id), "a confirmed selection survives later turnover");
                NativeQuickItemChecks.Until(() => { Call(library, "Poll"); return !(bool)Get(library, "Saving"); });
            }
            finally
            {
                Terraria.Main.ActiveWorldFileData = world;
                if ((Guid)Get(library, "selection") != Guid.Empty) Call(input, "ReturnExternalModal", late.Id);
                Set(library, "dialog", prior);
                Set(library, "selection", Guid.Empty);
                Neutral();
            }
        }

        internal static InstrumentLibraryWorker Open(string root)
        {
            var worker = new InstrumentLibraryWorker(new InstrumentLibraryStorage(root));
            try { WaitFor(worker, 0); }
            catch { worker.Stop(8000); throw; }
            return worker;
        }

        internal static string Scores(string root) => Path.Combine(root, "JueMingRData", "instruments", "scores");

        internal static InstrumentLibrarySnapshot Settled(InstrumentLibraryWorker worker, long ticket)
        {
            Require(ticket > 0, "library operation was accepted");
            return WaitFor(worker, ticket);
        }

        private static InstrumentLibrarySnapshot WaitFor(InstrumentLibraryWorker worker, long ticket)
        {
            NativeQuickItemChecks.Until(() =>
            {
                var snapshot = worker.Current;
                return snapshot != InstrumentLibrarySnapshot.Empty && snapshot.Completed == ticket &&
                    snapshot.Entries.All(e => !e.Pending);
            });
            return worker.Current;
        }

        internal static void WithWorker(string root, Action<InstrumentLibraryWorker> check)
        {
            var worker = Open(root);
            try { check(worker); }
            finally { Require(worker.Stop(8000), "isolated library worker releases its lease"); }
        }

        private sealed class SlowSource : IInstrumentFile
        {
            internal ManualResetEvent Reading, Release;
            internal string Path;
            internal int Reads;
            public byte[] Read(int maximumBytes, out string name)
            {
                Reads++;
                Reading.Set();
                if (!Release.WaitOne(8000)) throw new TimeoutException();
                if (Path != null) return new WindowsInstrumentFile(Path).Read(maximumBytes, out name);
                name = "等待";
                return Array.Empty<byte>();
            }
        }

        private static void CheckStop(string root, string path)
        {
            using (var reading = new ManualResetEvent(false))
            using (var releaseRead = new ManualResetEvent(false))
            {
                // Stall one source, leaving the real first entry staged and
                // another read queued, then simulate nonblocking host shutdown.
                var worker = Open(root);
                var slow = new SlowSource { Reading = reading, Release = releaseRead };
                try
                {
                    Require(worker.Import(new IInstrumentFile[] { new WindowsInstrumentFile(path), slow, slow }) != 0 &&
                        reading.WaitOne(8000) && worker.Current.Entries.Count == 0 && worker.Import(Files(path)) == 0,
                        "an active batch owns the only edit slot and does not expose staged entries");
                    worker.Stop(0);
                }
                finally { releaseRead.Set(); Require(worker.Stop(8000), "interrupted import worker returns its lease"); }
                Require(slow.Reads == 1 && worker.Current.Entries.Count == 0 && worker.Import(Files(path)) == 0 &&
                    Directory.GetFiles(Scores(root)).Length == 0,
                    "stop cancels later reads and never commits an import prefix");
            }
        }
    }
}
