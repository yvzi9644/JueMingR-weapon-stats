using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace JueMingR.Infrastructure.Instruments
{
    // Pin the directory chain only for the operation. Reject links at the
    // handle, not just in a prior attributes check followed by a second open.
    internal sealed class InstrumentFileSystem : IDisposable
    {
        private const uint OpenReparse = 0x00200000;
        private const uint BackupSemantics = 0x02000000;
        private const uint Read = 0x80000000, Write = 0x40000000, Delete = 0x10000;
        private readonly List<SafeFileHandle> pins = new List<SafeFileHandle>();
        private static readonly char[] Invalid = Path.GetInvalidFileNameChars();

        internal static string LocalPath(string path)
        {
            string root = Path.GetPathRoot(path);
            if (root?.Length != 3 || root[1] != ':' || path.IndexOf(':', 2) >= 0 ||
                new DriveInfo(root).DriveType == DriveType.Network)
                throw new FormatException("请选择本地 TXT 文件。");
            return Path.GetFullPath(path);
        }

        internal InstrumentFileSystem(string directory, bool create)
        {
            string path = LocalPath(directory);
            try
            {
                for (int i = 3; i <= path.Length; i++)
                {
                    if (i == 3 || i < path.Length && path[i] != Path.DirectorySeparatorChar) continue;
                    string part = path.Substring(0, i);
                    var pin = DirectoryHandle(part);
                    if (pin.IsInvalid && create && Marshal.GetLastWin32Error() == 2)
                    {
                        pin.Dispose();
                        Directory.CreateDirectory(part);
                        pin = DirectoryHandle(part);
                    }
                    pins.Add(pin);
                    Check(pin, true);
                }
            }
            catch { Dispose(); throw; }
        }

        private static SafeFileHandle DirectoryHandle(string path) =>
            OpenNative(path, 0x80, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, OpenReparse | BackupSemantics, IntPtr.Zero);

        public void Dispose()
        {
            foreach (var pin in pins) pin.Dispose();
            pins.Clear();
        }

        private static bool Reserved(string name)
        {
            int dot = name.IndexOf('.');
            var stem = (dot < 0 ? name : name.Substring(0, dot)).TrimEnd().ToUpperInvariant();
            return stem == "CON" || stem == "AUX" || stem == "NUL" || stem == "PRN" ||
                stem == "CONIN$" || stem == "CONOUT$" ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".IndexOf(stem[3]) >= 0;
        }

        internal static void RequireName(string name, bool edit = false)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." ||
                name.IndexOfAny(Invalid) >= 0 || Reserved(name) ||
                edit && (name.Trim() != name || name.EndsWith(".", StringComparison.Ordinal)))
                throw new FormatException("文件名无效，请换一个名称。");
            if (!Displayable(name)) throw new FormatException("文件名含无效字符。");
        }

        // NTFS can contain C1 controls and unpaired UTF-16 code units. Such
        // names must not reach single-line editing or text measurement.
        internal static bool Displayable(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsControl(name[i]) || name[i] == '\u2028' || name[i] == '\u2029') return false;
                if (!char.IsSurrogate(name[i])) continue;
                if (!char.IsSurrogatePair(name, i)) return false;
                i++;
            }
            return true;
        }

        private static NativeInfo Check(SafeFileHandle handle, bool directory)
        {
            if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info))
                throw new IOException("score-access", Marshal.GetLastWin32Error());
            if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) !=
                (directory ? FileAttributes.Directory : 0) || !directory && info.Links != 1)
                throw new FormatException(directory ? "目录无效，请检查路径及文件夹链接。" : "请选择本地普通文件，不支持链接。");
            return info;
        }

        // No sharing with writers or deleters. A move must use the same
        // DELETE-capable handle whose contents and object ID were checked.
        internal static FileStream Open(string path, FileMode mode = FileMode.Open, bool move = false)
        {
            bool write = mode != FileMode.Open;
            var handle = OpenNative(path, Read | (write ? Write : 0) | (move ? Delete : 0),
                write ? FileShare.None : FileShare.Read, IntPtr.Zero, mode, OpenReparse, IntPtr.Zero);
            try
            {
                Check(handle, false);
                return new FileStream(handle, write ? FileAccess.ReadWrite : FileAccess.Read);
            }
            catch { handle.Dispose(); throw; }
        }

        internal static byte[] Bytes(FileStream file, int maximum)
        {
            long length = file.Length;
            if (length > maximum) throw new FormatException("每份乐谱不能超过 4 MiB。");
            var bytes = new byte[(int)length];
            for (int offset = 0; offset < bytes.Length;)
            {
                int count = file.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
            return bytes;
        }

        private static string Digest(byte[] source)
        {
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(source));
        }

        internal static string Identity(FileStream file, byte[] source)
        {
            var info = Check(file.SafeFileHandle, false);
            return info.Volume.ToString("X8") + info.IndexHigh.ToString("X8") + info.IndexLow.ToString("X8") +
                info.CreationHigh.ToString("X8") + info.CreationLow.ToString("X8") + Digest(source);
        }

        internal static void VerifyName(FileStream file, string expected, string stem = null)
        {
            var path = new StringBuilder(512);
            uint count = FinalPath(file.SafeFileHandle, path, (uint)path.Capacity, 0);
            string actual = path.ToString();
            if (count == 0 || count >= path.Capacity ||
                !string.Equals(actual, @"\\?\" + expected, StringComparison.OrdinalIgnoreCase) ||
                stem != null && Path.GetFileNameWithoutExtension(actual.Substring(4)) != stem)
                throw new FormatException("文件已在外部改名，请刷新曲库。");
        }

        // FILE_RENAME_INFO with ReplaceIfExists=false. Only an actual
        // collision may select another suffix. Any other failure stops here.
        internal static bool Move(FileStream file, string destination)
        {
            if (destination.Length >= 260) throw new FormatException("曲库文件路径过长，请缩短文件名。");
            byte[] name = Encoding.Unicode.GetBytes(destination);
            int offset = 2 * IntPtr.Size + sizeof(int);
            byte[] data = new byte[offset + name.Length + 2];
            Array.Copy(BitConverter.GetBytes(name.Length), 0, data, offset - sizeof(int), sizeof(int));
            Array.Copy(name, 0, data, offset, name.Length);
            if (SetFileInformationByHandle(file.SafeFileHandle, 3, data, data.Length)) return true;
            int error = Marshal.GetLastWin32Error();
            if (error == 80 || error == 183) return false;
            throw new IOException("score-move", error);
        }

        internal static void RetireTemporary(FileStream file)
        {
            // Only an unpublished CreateNew candidate can reach this point.
            // If cleanup fails leave the private .part, never delete by path.
            SetFileInformationByHandle(file.SafeFileHandle, 4, new byte[] { 1 }, 1);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeInfo
        {
            internal FileAttributes Attributes;
            internal uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle OpenNative(string path, uint access, FileShare sharing, IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out NativeInfo info);
        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint FinalPath(SafeFileHandle handle, StringBuilder path, uint capacity, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int kind, byte[] data, int size);
    }
}
