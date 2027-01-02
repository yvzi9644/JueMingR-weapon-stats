using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using JueMingR.Platform.Instruments;
using static JueMingR.Infrastructure.Instruments.InstrumentFileSystem;

namespace JueMingR.Infrastructure.Instruments
{
    public sealed class InstrumentLibraryStorage : IInstrumentLibraryStorage
    {
        private readonly string directory, scores, recycle, lockPath;
        private FileStream lease;
        private bool disposed, scanned;
        private int available, byteLimit, remaining;

        public InstrumentLibraryStorage(string gameDirectory)
        {
            // Constructing the worker must not touch the installation.
            directory = Path.GetFullPath(Path.Combine(gameDirectory, "JueMingRData", "instruments"));
            scores = Path.Combine(directory, "scores");
            recycle = Path.Combine(directory, "recycle");
            lockPath = Path.Combine(directory, "scores.lock");
        }

        public void Dispose()
        {
            disposed = true;
            lease?.Dispose();
            lease = null;
        }

        public void OpenFolder()
        {
            using (new InstrumentFileSystem(scores, true))
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (!Path.IsPathRooted(explorer)) throw new IOException("score-shell-path");
                using (Process.Start(new ProcessStartInfo(explorer, "\"" + scores + "\"") { UseShellExecute = false })) { }
            }
        }

        public IReadOnlyList<InstrumentStoredFile> Scan(int maximumEntries, int maximumBytes, int maximumTotal, out string warning)
        {
            scanned = false;
            warning = null;
            if (disposed) throw new ObjectDisposedException(nameof(InstrumentLibraryStorage));
            using (new InstrumentFileSystem(directory, true))
            {
                // The lock belongs only to this directory library. Keep its
                // stable path across exits so two writers cannot race cleanup.
                try { if (lease == null) lease = Open(lockPath, FileMode.OpenOrCreate); }
                catch (IOException e) when ((e.HResult & 0xffff) == 32 || (e.HResult & 0xffff) == 33)
                { throw new FormatException("曲库正在使用中，请稍后刷新。"); }
                VerifyName(lease, lockPath);
                using (new InstrumentFileSystem(scores, true))
                {
                    var names = new List<string>();
                    foreach (string file in Directory.EnumerateFiles(scores))
                    {
                        if (!file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                        if (names.Count == maximumEntries)
                        {
                            warning = $"曲库超出 {maximumEntries} 首，仅显示前 {maximumEntries} 首";
                            break;
                        }
                        names.Add(file);
                    }

                    // Bound the result and live source bytes independently.
                    // An unreadable file gets a row, never an edit capability.
                    names.Sort(StringComparer.OrdinalIgnoreCase);
                    var result = new List<InstrumentStoredFile>(names.Count);
                    var seen = new HashSet<string>();
                    remaining = maximumTotal;
                    foreach (string path in names)
                    {
                        // Use the enumerated leaf verbatim. Path.GetFileName
                        // can reject a malformed name before per-file isolation.
                        string leaf = path.Substring(scores.Length + 1);
                        string name = leaf.Substring(0, leaf.Length - 4);
                        try
                        {
                            RequireName(name);
                            using (var file = Open(path))
                            {
                                if (file.Length > maximumBytes) throw new FormatException("每份乐谱不能超过 4 MiB。");
                                if (file.Length > remaining)
                                {
                                    warning = warning ?? "曲库文件合计超过 8 MiB，部分乐谱未加载";
                                    throw new FormatException("总量超出 8 MiB，请移出部分文件后刷新。");
                                }
                                var source = Bytes(file, maximumBytes);
                                var identity = Identity(file, source);
                                if (!seen.Add(identity)) throw new FormatException("文件发生变化，请刷新曲库。");
                                remaining -= source.Length;
                                result.Add(new InstrumentStoredFile(name, source, identity));
                            }
                        }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is FormatException)
                        {
                            result.Add(new InstrumentStoredFile(Displayable(name) ? name : "文件名无效", null, null,
                                error is FormatException ? error.Message : "无法读取文件，请检查后刷新。"));
                        }
                    }
                    // One scan immediately precedes each batch. Charge each
                    // confirmed publication once, without rescanning per copy.
                    available = warning == null ? maximumEntries - names.Count : 0;
                    byteLimit = maximumBytes;
                    scanned = true;
                    return result;
                }
            }
        }

        private void CheckWrite()
        {
            if (lease == null || !scanned) throw new FormatException("请刷新曲库后重试。");
            VerifyName(lease, lockPath);
        }

        public InstrumentStoredFile Create(string name, byte[] source)
        {
            RequireName(name);
            using (new InstrumentFileSystem(scores, false))
            {
                CheckWrite();
                if (available <= 0 || source.Length > byteLimit || source.Length > remaining)
                    throw new FormatException("曲库容量不足，请刷新后重试。");
                using (var file = Open(Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part"), FileMode.CreateNew, true))
                {
                    bool published = false;
                    try
                    {
                        file.Write(source, 0, source.Length);
                        file.Flush(true);
                        string actual = Publish(file, scores, name);
                        published = true;
                        available--;
                        remaining -= source.Length;
                        return Published(file, actual, source);
                    }
                    finally { if (!published) RetireTemporary(file); }
                }
            }
        }

        public InstrumentStoredFile Rename(string name, string identity, string newName)
        {
            RequireName(newName, true);
            return MoveEntry(name, identity, newName);
        }

        public void DeleteToRecycle(string name, string identity) => MoveEntry(name, identity, null);

        private InstrumentStoredFile MoveEntry(string name, string identity, string newName)
        {
            RequireName(name);
            using (new InstrumentFileSystem(scores, false))
            {
                CheckWrite();
                string path = Path.Combine(scores, name + ".txt");
                using (var file = Open(path, move: true))
                {
                    VerifyName(file, path, name);
                    byte[] bytes = Bytes(file, byteLimit);
                    if (identity == null || Identity(file, bytes) != identity)
                        throw new FormatException("文件已在外部更改，请刷新曲库。");
                    if (newName != null)
                        return Published(file, Publish(file, scores, newName), bytes);

                    using (new InstrumentFileSystem(recycle, true)) Publish(file, recycle, name);
                    available++;
                    remaining += bytes.Length;
                    return null;
                }
            }
        }

        // NTFS can tunnel the previous file's creation time into a reused
        // name. Sample the final identity on our still-pinned handle, for
        // both imports and renames. A failure here follows a committed move.
        private static InstrumentStoredFile Published(FileStream file, string name, byte[] bytes)
        {
            try { return new InstrumentStoredFile(name, bytes, Identity(file, bytes)); }
            catch (FormatException e) { throw new IOException("score-identity-after-move", e); }
        }

        private static string Publish(FileStream file, string folder, string name)
        {
            RequireName(name);
            for (int i = 1; i <= 10000; i++)
            {
                string stem = i == 1 ? name : name + " (" + i + ")";
                string path = Path.Combine(folder, stem + ".txt");
                if (Move(file, path)) return stem;
            }
            throw new FormatException("同名文件过多，请换一个名称。");
        }
    }

    public sealed class WindowsInstrumentFile : IInstrumentFile
    {
        private readonly string path;
        public WindowsInstrumentFile(string path) { this.path = path; }

        public byte[] Read(int maximumBytes, out string name)
        {
            if (string.IsNullOrEmpty(path)) throw new IOException("score-missing");
            if (!string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("请选择 .txt 文件。");
            string fullPath = LocalPath(path);
            name = Path.GetFileNameWithoutExtension(fullPath);
            RequireName(name);
            using (new InstrumentFileSystem(Path.GetDirectoryName(fullPath), false))
            using (var file = Open(fullPath))
            {
                VerifyName(file, fullPath);
                return Bytes(file, maximumBytes);
            }
        }
    }
}
