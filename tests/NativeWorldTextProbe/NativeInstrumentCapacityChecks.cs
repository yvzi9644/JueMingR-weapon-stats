using System;
using System.IO;
using System.Linq;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Instruments;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeInstrumentLibraryChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentCapacityChecks
    {
        private static int scans, parses;
        private static void Scan() => Interlocked.Increment(ref scans);
        private static void Parse() => Interlocked.Increment(ref parses);

        internal static void Run(string root, string path, Action<InstrumentLibrarySnapshot> checkFull)
        {
            var hooks = new Harmony("JueMingR.Tests.InstrumentCapacity");
            var scan = ScanDispatch;
            var parse = typeof(InstrumentSong).GetMethod("Parse");
            try
            {
                hooks.Patch(scan, prefix: new HarmonyMethod(typeof(NativeInstrumentCapacityChecks), nameof(Scan)));
                hooks.Patch(parse, prefix: new HarmonyMethod(typeof(NativeInstrumentCapacityChecks), nameof(Parse)));
                CheckCount(Path.Combine(root, "count"), path, checkFull);
                CheckBytes(Path.Combine(root, "bytes"));
                CheckEventCapacity(Path.Combine(root, "events"));
            }
            finally
            {
                hooks.Unpatch(scan, HarmonyPatchType.All, hooks.Id);
                hooks.Unpatch(parse, HarmonyPatchType.All, hooks.Id);
            }
        }

        // This real source fits in the picker directory. The nested library
        // destination exceeds MAX_PATH and must fail before publication.
        private static string LongName(string root)
        {
            string name = new string('x', 260 - Scores(root).Length - 5) + ".txt";
            string file = Path.Combine(root, name);
            Require(file.Length < 260 && Path.Combine(Scores(root), name).Length == 260, "destination-only path overflow");
            return file;
        }

        private static void CheckCount(string root, string path, Action<InstrumentLibrarySnapshot> checkFull)
        {
            WithWorker(root, worker =>
            {
                var paths = Enumerable.Range(0, 128).Select(i => Path.Combine(root, i + ".txt")).ToArray();
                for (int i = 0; i < paths.Length; i++)
                    File.WriteAllText(paths[i], "曲名=样本" + i + "\n类型=旋律\n1 - 0 0 |");
                int before = scans, initial = parses;
                Require(worker.Import(Files()) == 0 && worker.Import(Files(paths.Concat(new[] { path }).ToArray())) == 0 &&
                    scans == before && Directory.GetFiles(Scores(root)).Length == 0, "zero and 129 cannot queue any work");
                var batch = Settled(worker, worker.Import(Files(paths)));
                Require(batch.Imported == 128 && batch.Entries.Count == 128 && batch.Entries.All(e => e.CanPlay) &&
                    scans == before + 1 && parses == initial + 128, "128 files use one scan and one parse per unique source");
                string refused = LongName(root);
                File.WriteAllBytes(refused, Sample);
                var retry = Settled(worker, worker.Import(Files(refused, path)));
                Require(retry.Imported == 1 && retry.Entries[0].Name == "文件名" && retry.Message.Contains("第 1") &&
                    scans == before + 2, "a refused long name cannot reserve its content against a later valid name");

                // Repeated external copies share arrangements, not file IDs.
                for (int i = 129; i < 511; i++) File.WriteAllBytes(Path.Combine(Scores(root), i + ".txt"), Sample);
                var loaded = Settled(worker, worker.Refresh());
                Require(loaded.Entries.Count == 511 && loaded.Entries.Select(e => e.Id).Distinct().Count() == 511 &&
                    loaded.Entries.All(e => e.CanPlay) && scans == before + 3 && parses == initial + 129 &&
                    ReferenceEquals(loaded.Find(batch.Entries[0].Id), batch.Entries[0]),
                    "refresh reuses unchanged rows and identical content across 511 separate files");
                string tail = Path.Combine(root, "尾.txt");
                File.WriteAllText(tail, "曲名=尾\n类型=旋律\n2 - 0 0 |");
                File.WriteAllText(refused, "曲名=拒\n类型=旋律\n3 - 0 0 |");
                var full = Settled(worker, worker.Import(Files(refused, tail)));
                Require(full.Imported == 1 && full.Entries.Count == 512 && full.Entries[0].Name == "尾" &&
                    full.Entries[0].CanPlay && scans == before + 4 && parses == initial + 130 &&
                    Directory.GetFiles(Scores(root)).Length == 512, "a refused destination leaves the last slot for a valid tail");
                checkFull(full);
                var limit = Settled(worker, worker.Import(Files(path)));
                Require(limit.Imported == 0 && limit.Message.Contains("512") && limit.Entries.Count == 512 &&
                    Directory.GetFiles(Scores(root)).Length == 512, "full library rejects another selection without replacement");
                File.WriteAllBytes(Path.Combine(Scores(root), "513.txt"), Sample);
                var over = Settled(worker, worker.Refresh());
                Require(over.Entries.Count == 512 && over.Message.Contains("512") && Directory.GetFiles(Scores(root)).Length == 513,
                    "external overflow remains on disk with a bounded view and a warning");
            });
        }

        private static void CheckBytes(string root)
        {
            const int limit = 4 * 1024 * 1024;
            WithWorker(root, worker =>
            {
                string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt"), large = Path.Combine(root, "large.txt");
                string refused = LongName(root), tiny = Path.Combine(root, "z.txt");
                // Keep valid score text and pad with legal whitespace.
                var source = new byte[limit];
                for (int i = 0; i < source.Length; i++) source[i] = 32;
                Sample.CopyTo(source, 0);
                File.WriteAllBytes(a, source);
                source[Sample.Length] = 9;
                File.WriteAllBytes(b, source);
                source[Sample.Length + 1] = 9;
                File.WriteAllBytes(refused, source);
                using (var file = File.Create(large)) file.SetLength(limit + 1);
                File.WriteAllBytes(tiny, new byte[] { 1 });
                int before = scans;
                var one = Settled(worker, worker.Import(Files(large, a)));
                Require(one.Imported == 1 && one.Entries.Single().CanPlay && one.Message.Contains("4 MiB"),
                    "4 MiB + 1 is refused and the exact limit remains playable");
                var two = Settled(worker, worker.Import(Files(refused, b, tiny)));
                Require(two.Imported == 1 && two.Entries.Count == 2 && two.Entries.All(e => e.CanPlay) && scans == before + 2 &&
                    new FileInfo(Path.Combine(Scores(root), "b.txt")).Length == limit,
                    "failed publication releases all 4 MiB for the next file, with one scan per batch");
                var extra = Settled(worker, worker.Import(Files(tiny)));
                Require(extra.Imported == 0 && extra.Message.Contains("8 MiB") && Directory.GetFiles(Scores(root)).Length == 2,
                    "one byte above the aggregate limit is refused");
                File.Copy(large, Path.Combine(Scores(root), "large.txt"));
                File.Copy(tiny, Path.Combine(Scores(root), "z.txt"));
                var over = Settled(worker, worker.Refresh());
                Require(over.Entries.Count == 4 && over.Entries.Count(e => e.CanPlay) == 2 &&
                    over.Entries.Single(e => e.Name == "large").Status.Contains("4 MiB") &&
                    over.Entries.Single(e => e.Name == "z").Status.Contains("8 MiB") &&
                    over.Entries.Count(e => !e.CanEdit) == 2, "external overflows remain isolated and cannot be edited");
            });
        }

        private static void CheckEventCapacity(string root)
        {
            Directory.CreateDirectory(root);
            var worker = Open(root);
            try
            {
                // Seven generic scores yield 7 * 3 * 65,536 events. A solo
                // adds 21,845 to fill exactly floor(32 MiB / 24 bytes).
                var paths = new string[9];
                string bar = "1 1 1 1 |";
                string repeated = string.Concat(Enumerable.Repeat(bar, 65536 / 4));
                for (int i = 0; i < paths.Length; i++)
                {
                    paths[i] = Path.Combine(root, i + ".txt");
                    string body = i < 7 ? "类型=旋律\n" + repeated :
                        "类型=指法\n乐器=竖琴\n" + (i == 7 ? repeated.Substring(0, bar.Length * 5461) : "") + "1 0 0 0 |";
                    File.WriteAllText(paths[i], "曲名=计数" + i + "\n速度=400\n每拍格数=4\n拍号=1/4\n" + body);
                }
                long ticket = worker.Import(Files(paths));
                NativeQuickItemChecks.Until(() => worker.Current.Completed == ticket && worker.Current.Entries.All(e => !e.Pending));
                var entries = worker.Current.Entries;
                Require(entries.Count == 9 && entries.Take(8).All(e => e.CanPlay) &&
                    entries.Take(8).SelectMany(e => e.Song.Versions).Sum(v => v.Events.Count) == 1398101 &&
                    !entries[8].CanPlay && entries[8].Status.Contains("删除"), "one event past the budget blocks only that score");
                ticket = worker.Delete(entries[7].Id);
                NativeQuickItemChecks.Until(() => worker.Current.Completed == ticket && worker.Current.Entries.All(e => !e.Pending));
                Require(worker.Current.Find(entries[7].Id) == null && worker.Current.Find(entries[8].Id).CanPlay &&
                    ReferenceEquals(entries[0], worker.Current.Entries[0]), "deletion retries the blocked score without rebuilding ready songs");
            }
            finally { Require(worker.Stop(8000), "event capacity fixture closes"); }
        }
    }
}
