using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.Win32.SafeHandles;

namespace JueMingR.Setup
{
    // Only the outgoing container provides evidence independent of the expansion.
    // The receipt, a hash-shaped name or a self-consistent directory alone cannot.
    internal static class RuntimeCleanup
    {
        private sealed class PairChangedException : IOException
        {
            internal PairChangedException(Exception cause) : base("无法确认当前安装文件，请检查后重新安装。" + cause.Message, cause) { }
        }

        private static bool Bound(byte[] config, string id)
        {
            if (!ConfigOwnership.IsR(config) || string.IsNullOrEmpty(id)) return false;
            using (var input = new MemoryStream(config))
            {
                XNamespace ns = "urn:schemas-microsoft-com:asm.v1";
                var paths = XDocument.Load(input).Root.Element("runtime").Elements(ns + "assemblyBinding")
                    .Elements(ns + "dependentAssembly").Elements(ns + "codeBase").Select(e => (string)e.Attribute("href"));
                return paths.SequenceEqual(new[] { "0Harmony.dll", "JueMingR.Features.dll", "JueMingR.Infrastructure.dll",
                    "JueMingR.Platform.dll", "JueMingR.TerrariaHost.dll" }.Select(n => "JueMingR.Runtime/" + id + "/" + n));
            }
        }

        internal static OwnedSet Capture(string root, SetupPayload next, SetupResult result)
        {
            string dll = Path.Combine(root, "JueMingR.dll"), config = Path.Combine(root, "Terraria.exe.config");
            if (!File.Exists(dll) || !File.Exists(config)) return null;
            try
            {
                using (var container = new FileStream(dll, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var settings = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (container.Length > 67108864L * 11 || settings.Length > 32768) throw new InvalidDataException();
                    var old = OwnedFiles.ReadCurrentBundle(dll, root, new List<string>());
                    byte[] bytes = File.ReadAllBytes(config);
                    if (old == null || old.ConfigHash != SetupPayload.Hash(bytes) ||
                        !Bound(bytes, Path.GetFileName(old.Directory)) || !Bound(next.Config, next.PayloadId)) throw new InvalidDataException();
                    if (string.Equals(Path.GetFileName(old.Directory), next.PayloadId, StringComparison.OrdinalIgnoreCase)) return null;
                    // Never pass the uninstall set (it also owns the root DLL).
                    var expansion = new OwnedSet { Directory = old.Directory };
                    foreach (var member in old.Files)
                        if (Path.GetDirectoryName(member.Path) == old.Directory && member.Length > 0 && member.Length <= 67108864)
                            expansion.Files.Add(member);
                    if (expansion.Files.Count != 10) throw new InvalidDataException();
                    return expansion;
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException))
            {
                result.retained.Add("旧组件的程序与配置无法配对，保留原展开文件。");
                return null;
            }
        }

        // Absence, an untrusted expansion or contention only disables deletion.
        // Keep acquired handles on the caller's stack until the final pair check.
        private static SafeFileHandle PrepareRemoval(string root, OwnedSet old, SetupPayload next, SetupResult result,
            Stack<IDisposable> leases, List<FileStream> pending)
        {
            string runtime = Path.Combine(root, "JueMingR.Runtime");
            string id = old == null ? null : Path.GetFileName(old.Directory);
            try
            {
                TargetSafety.CheckPath(runtime, true, true);
                if (!Directory.Exists(runtime)) return null;
                // Pin ancestors from the volume down, then open each leaf without
                // following a reparse point. No rename gap before disposition.
                var chain = new Stack<string>();
                for (var node = new DirectoryInfo(runtime); node.Parent != null; node = node.Parent) chain.Push(node.FullName);
                foreach (string parent in chain) leases.Push(Open(parent, true, false));
                int unknown = Directory.EnumerateDirectories(runtime).Select(Path.GetFileName).Count(name =>
                    !string.Equals(name, id, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, next.PayloadId, StringComparison.OrdinalIgnoreCase));
                if (unknown != 0) result.retained.Add("另有 " + unknown + " 个历史或未知目录缺少独立清单，已保留。");
                if (old == null || !Directory.Exists(old.Directory)) return null;
                TargetSafety.CheckPath(old.Directory, true, false);
                var folder = Open(old.Directory, true, true);
                leases.Push(folder);
                foreach (var member in old.Files)
                {
                    TargetSafety.CheckPath(member.Path, false, true);
                    if (!File.Exists(member.Path)) continue;
                    TargetSafety.CheckUnlocked(member.Path);
                    var handle = Open(member.Path, false, true);
                    leases.Push(handle);
                    var file = new FileStream(handle, FileAccess.Read);
                    leases.Push(file);
                    if (file.Length != member.Length || Hash(file) != member.Hash)
                    {
                        file.Dispose();
                        result.retained.Add(id + " 中的 " + Path.GetFileName(member.Path) + " 内容已变，已保留。");
                        continue;
                    }
                    pending.Add(file);
                }
                return folder;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException))
            {
                result.retained.Add((id ?? "旧组件") + " 清理停止，未处理的内容已保留。" + ex.Message);
                return null;
            }
        }

        internal static void Run(string root, OwnedSet old, SetupPayload next, SetupResult result, Action<string> beforeStep)
        {
            string id = old == null ? null : Path.GetFileName(old.Directory);
            int count = 0;
            long bytes = 0;
            var leases = new Stack<IDisposable>();
            try
            {
                var pending = new List<FileStream>();
                var folder = PrepareRemoval(root, old, next, result, leases, pending);
                // Receipt writing and optional preflight occur after the first
                // readback. Even a fresh install or a skipped cleanup must pass
                // this gate. Hold both handles until the last deletion.
                try
                {
                    beforeStep?.Invoke("verify-runtime-binding");
                    foreach (string name in new[] { "JueMingR.dll", "Terraria.exe.config" })
                    {
                        string path = Path.Combine(root, name);
                        TargetSafety.CheckPath(path, false, false);
                        var handle = Open(path, false, false);
                        leases.Push(handle);
                        var file = new FileStream(handle, FileAccess.Read);
                        leases.Push(file);
                        if (Hash(file) != (name == "JueMingR.dll" ? next.DllHash : next.ConfigHash))
                            throw new IOException(name + " 内容已变化。");
                    }
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException))
                {
                    result.dllSha256 = result.configSha256 = null;
                    result.failedStep = "verify-installed-pair";
                    if (folder != null) result.retained.Add(id + " 的原展开文件已保留。");
                    throw new PairChangedException(ex);
                }
                if (folder == null) return;
                foreach (var file in pending)
                {
                    beforeStep?.Invoke("remove-runtime-member");
                    TargetSafety.CheckProcesses(root);
                    long length = file.Length;
                    Delete(file.SafeFileHandle);
                    file.Dispose();
                    count++;
                    bytes += length;
                }
                if (Directory.EnumerateFileSystemEntries(old.Directory).Any())
                    result.retained.Add(id + " 中的日志或其他内容已保留。");
                else
                {
                    TargetSafety.CheckProcesses(root);
                    Delete(folder); // Non-recursive: the filesystem also requires emptiness.
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException || ex is StackOverflowException || ex is PairChangedException))
            {
                result.retained.Add((id ?? "旧组件") + " 清理停止，未处理的内容已保留。" + ex.Message);
            }
            finally
            {
                while (leases.Count != 0) leases.Pop().Dispose();
                if (count != 0) result.completed.Add("旧组件 " + id + " 已删除 " + count + " 个文件，共 " + bytes + " 字节。");
            }
        }

        private static string Hash(Stream stream)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static SafeFileHandle Open(string path, bool directory, bool delete)
        {
            const uint readAttributes = 0x80, genericRead = 0x80000000, deleteAccess = 0x10000;
            const uint openReparsePoint = 0x200000, backupSemantics = 0x2000000;
            var handle = CreateFile(path, (directory ? readAttributes : genericRead) | (delete ? deleteAccess : 0),
                directory ? FileShare.ReadWrite : FileShare.None, IntPtr.Zero, FileMode.Open,
                openReparsePoint | (directory ? backupSemantics : 0), IntPtr.Zero);
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out FileInfoNative info) ||
                (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != (directory ? FileAttributes.Directory : 0) ||
                (!directory && info.Links != 1))
            {
                handle.Dispose();
                throw new IOException("路径含链接、文件被占用或权限不足。");
            }
            return handle;
        }

        private static void Delete(SafeFileHandle handle)
        {
            // FileDispositionInfo acts on the exact handle used for the hash.
            int remove = 1;
            if (!SetFileInformationByHandle(handle, 4, ref remove, sizeof(int)))
                throw new IOException("无法删除旧组件，文件可能正在使用。");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInfoNative
        {
            internal FileAttributes Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, ref int info, int size);
    }
}
