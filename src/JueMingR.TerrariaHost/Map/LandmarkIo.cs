using System;
using System.IO;
using System.Threading;
using System.Security.Cryptography;
using System.Threading.Tasks;
using JueMingR.Features.Landmarks;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Settings;

namespace JueMingR.TerrariaHost.Map
{
    // Only the game thread submits work. Serialize saves and subsequent
    // opens (including a rapid off/on) without waiting in a session callback.
    internal sealed class LandmarkIo
    {
        private Task tail = Task.CompletedTask;
        private int outstanding;
        private string error;
        internal string TakeError() => Interlocked.Exchange(ref error, null);
        internal bool Enqueue(Action job) => Schedule(job, false);
        internal bool Available => Volatile.Read(ref outstanding) < 8;
        internal bool ScheduleSave(LandmarkRequest request, long version, LandmarkRecord record, bool final)
        {
            return Schedule(() =>
            {
                var receipt = request.Save(version, record);
                if (receipt.Status == LandmarkSaveStatus.Busy)
                    Interlocked.Exchange(ref error, "地标文件正被占用，最新位置尚未保存。");
                else if (receipt.Status == LandmarkSaveStatus.Failed)
                    Interlocked.Exchange(ref error, receipt.Write?.CommitUnconfirmed == true ?
                        "地标记录保存结果未确认，已停止本次保存。" : "地标记录保存失败，请检查文件权限或外部修改。");
            }, final);
        }
        private bool Schedule(Action job, bool final)
        {
            // One reserved exit slot keeps the final snapshot ahead of a
            // subsequent read without blocking the session callback.
            if (Volatile.Read(ref outstanding) >= (final ? 9 : 8)) return false;
            Interlocked.Increment(ref outstanding);
            tail = tail.ContinueWith(_ =>
            {
                try { job(); }
                catch { Interlocked.Exchange(ref error, "地标记录保存失败，请检查文件权限或外部修改。"); }
                finally { Interlocked.Decrement(ref outstanding); }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            return true;
        }
        internal void Stop(int milliseconds) => tail.Wait(milliseconds);
    }

    internal enum LandmarkSaveStatus { Saved, Busy, Failed }
    internal sealed class LandmarkSaveReceipt
    {
        internal readonly long Version;
        internal readonly LandmarkRecord Record;
        internal readonly LandmarkSaveStatus Status;
        internal readonly PreferenceWriteResult Write;
        internal LandmarkSaveReceipt(long version, LandmarkRecord record, LandmarkSaveStatus status, PreferenceWriteResult write)
        { Version = version; Record = record; Status = status; Write = write; }
    }

    // One load incarnation. No Terraria object crosses the worker boundary.
    // Only an accepted, completed request can issue writes. Its original
    // read identity stays worker-owned, even for the last save after leaving.
    internal sealed class LandmarkRequest
    {
        internal readonly Guid World;
        internal readonly int Width, Height;
        internal readonly bool Multiplayer, Guest;
        internal bool Partial => Multiplayer && FromFile == null;
        private readonly LandmarkRequest snapshot;
        private readonly string document;
        private readonly LandmarkCodec codec;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private string identity;
        internal volatile bool Complete;
        internal LandmarkRecord Prior;
        internal LandmarkBox[] FromFile;
        internal long Length, Signature;
        internal string Warning;
        internal bool CanSave => document != null && Warning == null;

        internal LandmarkRequest(string root, Guid world, int width, int height, bool multiplayer, bool guest, LandmarkRequest snapshot)
        {
            World = world; Width = width; Height = height; Multiplayer = multiplayer; this.snapshot = snapshot;
            Guest = guest;
            if (world == Guid.Empty) return;
            document = Path.Combine(root, "records", "landmarks", guest ? "remote" : "local", world.ToString("N") + ".json");
            codec = new LandmarkCodec(world, width, height);
        }
        internal void Cancel() => cancellation.Cancel();

        private void ReadRecord()
        {
            if (document == null) return;
            try
            {
                using (var storage = AtomicFileDocument.ForArchiveRead(document, PreferenceJson.MaximumBytes))
                {
                    var read = storage.Read();
                    identity = read.Identity;
                    if (read.Status == PreferenceReadStatus.Loaded) Prior = codec.Decode(read.Contents);
                    else if (read.Status != PreferenceReadStatus.Missing)
                        Warning = read.Status == PreferenceReadStatus.Busy ? "地标记录被占用，本次不保存。" : "地标记录无法读取，请检查权限和文件大小。本次不保存。";
                }
            }
            catch (PreferenceFormatException ex)
            {
                Warning = ex.Status == PreferenceStatus.UnsupportedVersion || ex.Status == PreferenceStatus.UnknownFields
                    ? "地标记录格式不兼容，请更新决明 R。原文件已保留。" : "地标记录损坏或世界不符，原文件已保留。";
            }
            catch { Warning = "无法读取地标记录，请检查文件权限。本次不保存。"; }
        }

        internal void Read(byte[] bytes)
        {
            try
            {
                if (cancellation.IsCancellationRequested) return;
                ReadRecord();
                if (cancellation.IsCancellationRequested) return;
                if (snapshot != null)
                {
                    // A same-session re-enable reuses only the completed
                    // terrain. Pillar history is reopened after queued saves.
                    Length = snapshot.Length; Signature = snapshot.Signature;
                    FromFile = snapshot.FromFile != null && Prior != null && Prior.Length == Length &&
                        Prior.Signature == Signature ? Prior.Terrain : snapshot.FromFile;
                    return;
                }
                if (bytes == null) return;
                TerrainScan.ValidateSnapshot(bytes, World, Width, Height);
                Length = bytes.Length;
                using (var sha = SHA256.Create()) Signature = BitConverter.ToInt64(sha.ComputeHash(bytes), 0) & long.MaxValue;
                if (Prior != null && Prior.Terrain.Length != 0 && Prior.Length == Length && Prior.Signature == Signature)
                    FromFile = Prior.Terrain;
                else FromFile = TerrainScan.Decode(bytes, World, Width, Height, cancellation.Token);
            }
            catch { FromFile = null; }
            finally { Complete = true; }
        }

        internal volatile LandmarkSaveReceipt LastSave;
        internal LandmarkSaveReceipt Save(long version, LandmarkRecord record)
        {
            // The serial worker alone advances identity. The exit snapshot
            // may already have been committed by the ordinary in-flight job.
            var previous = LastSave;
            if (previous != null && (previous.Status == LandmarkSaveStatus.Failed ||
                previous.Status == LandmarkSaveStatus.Saved && previous.Version >= version)) return previous;
            var status = LandmarkSaveStatus.Failed;
            PreferenceWriteResult write = null;
            try
            {
                using (var storage = AtomicFileDocument.ForArchiveRead(document, PreferenceJson.MaximumBytes))
                {
                    var current = storage.Read();
                    if (current.Status == PreferenceReadStatus.Busy) status = LandmarkSaveStatus.Busy;
                    else if (identity != null && current.Identity == identity &&
                        (current.Status == PreferenceReadStatus.Loaded || current.Status == PreferenceReadStatus.Missing))
                    {
                        write = storage.Write(identity, codec.Encode(record));
                        if (write.Status == PreferenceWriteStatus.Saved && !write.CommitUnconfirmed && write.Identity != null)
                        { identity = write.Identity; status = LandmarkSaveStatus.Saved; }
                    }
                }
            }
            catch { status = LandmarkSaveStatus.Failed; }
            if (status == LandmarkSaveStatus.Failed) identity = null;
            return LastSave = new LandmarkSaveReceipt(version, record, status, write);
        }
    }
}
