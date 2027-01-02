using System;
using System.IO;
using System.Linq;
using System.Text;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeInstrumentLibraryChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentDirectoryChecks
    {
        private static readonly byte[] Other = Encoding.UTF8.GetBytes("曲名=新版\n类型=旋律\n2 - 0 0 |");

        internal static void Run(string root, string path)
        {
            CheckIsolation(Path.Combine(root, "old"), path);
            CheckImport(Path.Combine(root, "batch"), path);
            CheckRefresh(Path.Combine(root, "edit"));
        }

        private static void CheckIsolation(string root, string path)
        {
            string folder = Path.GetDirectoryName(Scores(root));
            Directory.CreateDirectory(folder);
            var retired = new[] { "scores.jmis", "scores.jmis.bak", "scores.jmis.tmp", "scores.jmis.lock",
                "scores.migrating", "scores.migrated", "library.jmil", "library.jmil.bak", "library.jmil.tmp", "library.jmil.lock" };
            var bytes = new byte[] { 1, 2, 3 };
            foreach (string file in retired) File.WriteAllBytes(Path.Combine(folder, file), bytes);
            // An inaccessible legacy file cannot block a TXT reader. Only
            // the new library lease may block edits and must be retryable.
            using (File.Open(Path.Combine(folder, "scores.jmis"), FileMode.Open, FileAccess.Read, FileShare.None))
            using (File.Open(Path.Combine(folder, "scores.jmis.lock"), FileMode.Open, FileAccess.Read, FileShare.None))
            WithWorker(root, worker =>
            {
                Require(worker.Current.Writable && worker.Current.Entries.Count == 0, "legacy files cannot seed or lock the TXT directory");
                WithWorker(root, competitor =>
                    Require(!competitor.Current.Writable && competitor.Import(Files(path)) == 0, "one TXT writer owns the lease"));
                var row = Settled(worker, worker.Import(Files(path))).Entries.Single();
                Require(row.CanPlay && Settled(worker, worker.Delete(row.Id)).Entries.Count == 0, "TXT import and recycle ignore retired data");
            });
            WithWorker(root, worker => Require(worker.Current.Writable && worker.Current.Entries.Count == 0,
                "reopening after recycle stays empty and can reacquire the lease"));
            Require(retired.All(file => File.ReadAllBytes(Path.Combine(folder, file)).SequenceEqual(bytes)),
                "retired files, locks and markers remain byte-identical");
        }

        private static void CheckImport(string root, string path)
        {
            Directory.CreateDirectory(root);
            string bad = Path.Combine(root, "损坏.txt"), empty = Path.Combine(root, "空.txt"),
                invalid = Path.Combine(root, "乱码.txt"), wrong = Path.Combine(root, "无效.mid"),
                good = Path.Combine(root, "最后.txt"), missing = Path.Combine(root, "缺失.txt");
            File.WriteAllText(bad, "曲名=坏谱\n类型=旋律\n1 0 0 |");
            File.WriteAllBytes(empty, Array.Empty<byte>());
            File.WriteAllBytes(invalid, new byte[] { 0xff });
            File.WriteAllBytes(wrong, Sample.Concat(new byte[] { 10 }).ToArray());
            File.WriteAllText(good, "曲名=末尾\r\n类型=指法\r\n乐器=竖琴\r\n2 - 0 0 |", new UTF8Encoding(true));
            WithWorker(root, worker =>
            {
                var original = Settled(worker, worker.Import(Files(path))).Entries.Single();
                var batch = Settled(worker, worker.Import(Files(bad, wrong, empty, missing, invalid, path, good, good)));
                var list = batch.Entries;
                Require(batch.Imported == 4 && list.Count == 5 && list[0].Name == "损坏" && list[0].Status.Contains("第 3 行") &&
                    !list[0].CanPlay && list[1].Name == "空" && list[1].Song == null && list[2].Name == "乱码" &&
                    list[2].Song == null && list[3].Name == "最后" && list[3].Song?.Name == "末尾" && list[3].CanPlay &&
                    ReferenceEquals(list[4], original) && batch.Message.Contains("导入 4") && batch.Message.Contains("跳过 4") &&
                    batch.Message.Contains("第 2") && batch.Message.Contains(".txt"),
                    "mixed batch reports the first rejection, keeps malformed files and reaches the valid tail");
                var rejected = Settled(worker, worker.Import(Files(path)));
                Require(rejected.Imported == 0 && rejected.Message.Contains("相同") && Directory.GetFiles(Scores(root)).Length == 5,
                    "identical content is not copied again");
            });
            WithWorker(root, worker =>
            {
                var list = worker.Current.Entries;
                Require(list.Count == 5 && list.Single(e => e.Name == "损坏").Status.Contains("第 3 行") &&
                    list.Single(e => e.Name == "空").Song == null && list.Single(e => e.Name == "乱码").Song == null &&
                    list.Count(e => e.CanPlay) == 2, "cold reopen isolates syntax, empty and encoding errors");
                var broken = list.Single(e => e.Name == "损坏");
                File.WriteAllBytes(Path.Combine(Scores(root), "损坏.txt"), Other);
                var fixedList = Settled(worker, worker.Refresh());
                Require(fixedList.Find(broken.Id) == null && fixedList.Entries.Single(e => e.Name == "损坏").CanPlay,
                    "external repair replaces the stale error row");
                var goodRow = list.Single(e => e.Name == "最后");
                var after = Settled(worker, worker.Rename(goodRow.Id, "文件名"));
                Require(after.Find(goodRow.Id)?.Name == "文件名 (2)" && ReferenceEquals(after.Find(goodRow.Id).Song, goodRow.Song),
                    "rename collision is displaced, preserving arrangement and identity");
                Settled(worker, worker.Delete(goodRow.Id));
                Require(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Scores(root)), "recycle", "文件名 (2).txt"))
                    .SequenceEqual(File.ReadAllBytes(good)), "rename and recycle preserve BOM, CRLF and title byte for byte");
            });
        }

        private static void CheckRefresh(string root)
        {
            WithWorker(root, worker =>
            {
                string scores = Scores(root), file = Path.Combine(scores, "拖入.TXT"), next = Path.Combine(scores, "外部.txt");
                File.WriteAllBytes(file, Sample);
                File.WriteAllBytes(Path.Combine(scores, "跳过.txt.bak"), Sample);
                var row = Settled(worker, worker.Refresh()).Entries.Single();
                File.Move(file, next);
                var renamed = Settled(worker, worker.Refresh()).Entries.Single();
                Require(renamed.Name == "外部" && renamed.Id == row.Id && row.CanPlay && ReferenceEquals(renamed.Song, row.Song),
                    "external rename keeps the same source without parsing again");
                var mtime = File.GetLastWriteTimeUtc(next);
                File.WriteAllBytes(next, Other);
                File.SetLastWriteTimeUtc(next, mtime);
                Require(Sample.Length == Other.Length && File.GetLastWriteTimeUtc(next) == mtime, "same size and timestamp fixture");
                var failed = Settled(worker, worker.Rename(row.Id, "误改"));
                Require(failed.RenamedId == null && failed.Message != null && !File.Exists(Path.Combine(scores, "误改.txt")) &&
                    File.ReadAllBytes(next).SequenceEqual(Other), "stale rename cannot change a newer revision");
                var changed = Settled(worker, worker.Refresh()).Entries.Single();
                Require(changed.Id != row.Id && changed.Song?.Name == "新版" && worker.Delete(row.Id) == 0,
                    "refresh sees an equal-size, equal-time edit and refuses obsolete commands");
                File.Move(next, file);
                File.Copy(file, next);
                var refused = Settled(worker, worker.Delete(changed.Id));
                Require(refused.Message != null && File.ReadAllBytes(next).SequenceEqual(Other),
                    "a byte-identical replacement cannot be recycled by a stale command");
                File.Delete(file);
                using (File.Open(next, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var locked = Settled(worker, worker.Refresh()).Entries.Single();
                    Require(!locked.CanPlay && !locked.CanEdit && worker.Delete(locked.Id) == 0,
                        "unreadable rows have no stale play or delete authority");
                }
                Require(Settled(worker, worker.Refresh()).Entries.Single().CanPlay, "refresh recovers an unlocked file");
                File.Delete(next);
                Require(Settled(worker, worker.Refresh()).Entries.Count == 0, "external deletion retires the entry");
            });
        }
    }
}
