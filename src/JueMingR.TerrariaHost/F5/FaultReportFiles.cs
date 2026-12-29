using System;
using System.IO;

namespace JueMingR.TerrariaHost.F5
{
    // Worker-only. Rotate just our fixed slots across launches, without
    // enumerating, pruning or following links to unrelated user files.
    internal sealed class FaultReportFiles
    {
        private const int Slots = 16;
        private readonly string root;
        private int next = -1;

        internal FaultReportFiles(string gameDirectory) { root = gameDirectory; }

        internal bool TryWrite(string alias, string text)
        {
            try
            {
                string directory = Child(Child(Child(root, "JueMingRData"), "diagnostics"),
                    alias == null ? "faults" : "f5");
                if (alias != null) return Commit(Path.Combine(directory, alias), text);
                if (next < 0) next = FirstSlot(directory);
                for (int i = 0; i < Slots; i++)
                {
                    string path = Path.Combine(directory, Slot(next));
                    next = (next + 1) % Slots;
                    // An interrupted process or another writer can own a
                    // candidate. Never adopt it or let it block all restarts.
                    if (Occupied(path)) continue;
                    if (Commit(path, text)) return true;
                }
                return false;
            }
            catch (Exception) { return false; }
        }

        private static bool Commit(string path, string text)
        {
            string temporary = null;
            try
            {
                // Create exclusively, then replace the directory entry. Never
                // truncate an earlier report if the write itself fails.
                using (var stream = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    temporary = path + ".tmp";
                    using (var writer = new StreamWriter(stream)) writer.Write(text);
                }
                if (File.Exists(path))
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
                    File.Replace(temporary, path, null);
                }
                else File.Move(temporary, path);
                temporary = null;
                return true;
            }
            // Try another slot only for local contention. Other I/O failures
            // (including disk full) stop this attempt at the outer boundary.
            catch (IOException error) when ((error.HResult & 65535) == 32 || (error.HResult & 65535) == 80)
            { return false; }
            finally
            {
                if (temporary != null)
                    try { File.Delete(temporary); }
                    catch (Exception) { /* Leave a locked candidate alone. */ }
            }
        }

        private static string Child(string parent, string name)
        {
            // The host has already qualified the game root. Check descendants
            // one at a time before creating children, including after restart.
            string path = Path.Combine(parent, name);
            if ((Directory.CreateDirectory(path).Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException();
            return path;
        }

        private static string Slot(int index) => "fault-" + index.ToString("D2") + ".txt";

        private static bool Occupied(string path) =>
            File.Exists(path + ".tmp") || Directory.Exists(path + ".tmp") || Directory.Exists(path);

        private static int FirstSlot(string directory)
        {
            int oldest = 0;
            DateTime time = DateTime.MaxValue;
            for (int i = 0; i < Slots; i++)
            {
                string path = Path.Combine(directory, Slot(i));
                if (Occupied(path)) continue;
                if (!File.Exists(path)) return i;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                DateTime written = File.GetLastWriteTimeUtc(path);
                if (written < time) { oldest = i; time = written; }
            }
            return oldest;
        }
    }
}
