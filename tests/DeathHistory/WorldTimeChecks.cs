using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using JueMingR.Features.WorldTime;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Settings;

namespace JueMingR.ArchitectureTests
{
    internal static class WorldTimeChecks
    {
        internal static void Check(IList<string> failures)
        {
            try { ReenterDuringFinalWrite(); } catch (Exception e) { failures.Add("world time retirement: " + e.Message); }
            try { FinalFailureIsNotForgotten(); } catch (Exception e) { failures.Add("world time final receipt: " + e.Message); }
            try { FinalRetrySuccess(); } catch (Exception e) { failures.Add("world time final retry: " + e.Message); }
            try { BusyReentry(0); BusyReentry(100); } catch (Exception e) { failures.Add("world time read recovery: " + e.Message); }
            try { RecoverAtCapacity(); } catch (Exception e) { failures.Add("world time capacity: " + e.Message); }
            try { PartialConfirmation(); } catch (Exception e) { failures.Add("world time suffix: " + e.Message); }
            try { ProtectedWrite(); } catch (Exception e) { failures.Add("world time protected write: " + e.Message); }
            string folder = Path.Combine(Path.GetTempPath(), "JueMingR-time-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            long now = 0; var time = new WorldTimeHistory(pair => new AtomicFileDocument(Path.Combine(folder, pair + ".json"), 65536, true), () => now);
            bool stopped = false;
            try
            {
                time.BeginSession(1); time.Advance(86400.75); time.UsePair(new string('a', 64));
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Days == 1 && Math.Abs(time.Total - 86400.75) < 0.001, "late load preserves observed fractional contribution");
                now = 15000; time.Poll(); // no further positive Advance: freeze
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Saved; });
                DeathArchiveChecks.Require(time.Days == 1, "frozen dirty contribution saved without advancing integer");
                time.Advance(86399.25); time.EndSession(); time.BeginSession(2); time.UsePair(new string('a', 64));
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Days == 2 && time.Total == 172800, "normal end flushes last fraction exactly once");
                time.BeginSession(3); time.UsePair(new string('b', 64));
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 0, "time separated by reliable pair");
                time.Advance(0); now += 20000; time.Poll();
                DeathArchiveChecks.Require(!File.Exists(Path.Combine(folder, new string('b', 64) + ".json")), "zero contribution does not create a default file");
            }
            catch (Exception e) { failures.Add("world time: " + e.Message); }
            finally { stopped = time.Stop(3000); if (!stopped) failures.Add("world time worker did not stop"); if (stopped) Directory.Delete(folder, true); }
        }
        private sealed class BusyTime : IPreferenceStorage
        {
            private readonly string error;
            internal BusyTime(string error = "busy") { this.error = error; }
            public PreferenceReadResult Read() => new PreferenceReadResult(PreferenceReadStatus.Busy, null, null, error);
            public PreferenceWriteResult Write(string identity, byte[] bytes) => throw new InvalidOperationException("unread baseline");
            public void Dispose() { }
        }
        private static void RecoverAtCapacity()
        {
            bool unavailable = true;
            int opened = 0;
            var time = new WorldTimeHistory(pair =>
            {
                opened++;
                if (unavailable) return new BusyTime(pair);
                return new BlockingTime(() => null, _ => { });
            }, () => 0);
            try
            {
                for (int i=0; i<32; i++)
                {
                    string pair = i.ToString("x64");
                    time.BeginSession(i+1); time.UsePair(pair); time.Advance(10+i); time.EndSession();
                    DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.BackgroundError == pair; });
                }
                unavailable = false;
                string other = new string('b',64);
                time.BeginSession(33); time.Advance(5); time.UsePair(other); time.Advance(6); time.Poll();
                DeathArchiveChecks.Require(!time.HasPair && opened == 32 && time.Total == 0 && time.Error == "world-time-pending-capacity",
                    "full failure set rejects both unattributed and new-pair increments with a visible capacity error");
                time.BeginSession(34); time.Advance(5); time.UsePair(3.ToString("x64")); time.Advance(2);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 15 && time.Error == null, "only the attributed tail and new contribution drain");
                time.BeginSession(35); time.Advance(6); time.UsePair(other);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 6 && opened == 34, "reclaimed capacity accepts a new identity and pre-bind contribution");
            }
            finally { DeathArchiveChecks.Require(time.Stop(3000), "capacity drain"); }
        }
        private static void PartialConfirmation()
        {
            var entered = new ManualResetEvent(false); var release = new ManualResetEvent(false);
            int writes=0; long now=0; byte[] saved=null;
            var time = new WorldTimeHistory(_ => new RetryTime(() => saved, bytes =>
            {
                int n = Interlocked.Increment(ref writes);
                if (n == 1) { entered.Set(); release.WaitOne(); }
                if (n == 2) return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure,"saved","pre-write-failure");
                saved = bytes;
                return new PreferenceWriteResult(PreferenceWriteStatus.Saved,"saved",null);
            }), () => now);
            try
            {
                string pair = new string('a',64);
                time.BeginSession(1); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                time.Advance(100); now=15000; time.Poll();
                DeathArchiveChecks.Require(entered.WaitOne(3000), "periodic prefix in flight");
                time.Advance(20); time.EndSession(); release.Set();
                time.BeginSession(2); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 120 && writes == 2, "successful periodic prefix was not re-added after final failure");
                time.BeginSession(3); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 120 && writes == 3, "only the known unwritten suffix was saved once");
            }
            finally { release.Set(); DeathArchiveChecks.Require(time.Stop(3000), "suffix drain"); entered.Dispose(); release.Dispose(); }
        }
        private static void ProtectedWrite()
        {
            int opened = 0;
            var time = new WorldTimeHistory(key =>
            {
                opened++;
                return new RetryTime(() => null, bytes => new PreferenceWriteResult(PreferenceWriteStatus.Conflict, null, "external-change", false, true));
            }, () => 0);
            string pair = new string('a', 64);
            try
            {
                time.BeginSession(1); time.UsePair(pair); time.Advance(123);
                time.BeginSession(2); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Error != null; });
                DeathArchiveChecks.Require(!time.Known && !time.CommitUnconfirmed && opened == 1 && time.Error == "external-change",
                    "a protected conflict cannot be treated as a transient initial read or an unknown commit");
            }
            finally { DeathArchiveChecks.Require(time.Stop(3000), "protected write drain"); }
        }
        private static void BusyReentry(int initial)
        {
            string pair = new string('d', 64);
            var files = new Dictionary<string, byte[]>();
            IPreferenceStorage Open(string key) => new BlockingTime(() => files.TryGetValue(key, out var bytes) ? bytes : null, bytes => files[key] = bytes);
            if (initial != 0)
            {
                var seed = new WorldTimeHistory(Open, () => 0);
                seed.BeginSession(1); seed.UsePair(pair); seed.Advance(initial);
                DeathArchiveChecks.Require(seed.Stop(3000), "initial time baseline committed");
            }
            int opened = 0;
            long now = 0;
            var time = new WorldTimeHistory(key => ++opened == 1 ? new BusyTime() : Open(key), () => now);
            try
            {
                time.BeginSession(2); time.UsePair(pair); time.Advance(86400);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Error != null; });
                DeathArchiveChecks.Require(!time.Known, "busy baseline never shown as a known day");
                time.BeginSession(3); time.UsePair(pair); time.Advance(86400);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known || time.Error != null; });
                DeathArchiveChecks.Require(time.Known && time.Total == initial + 172800, "same pair recovers each unwritten day once");
                now = 12000;
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Saved; });
            }
            finally { DeathArchiveChecks.Require(time.Stop(3000), "time read recovery drain"); }
            for (int n = 0; n < 2; n++)
            {
                var check = new WorldTimeHistory(Open, () => 0);
                try
                {
                    check.BeginSession(4+n); check.UsePair(pair);
                    DeathHistoryWorkerChecks.Wait(() => { check.Poll(); return check.Known; });
                    DeathArchiveChecks.Require(check.Total == initial + 172800, "periodic and final saves do not double the recovered tail");
                }
                finally { DeathArchiveChecks.Require(check.Stop(3000), "time readback drain"); }
            }
        }
        private static void ReenterDuringFinalWrite()
        {
            var entered = new ManualResetEvent(false); var release = new ManualResetEvent(false); byte[] saved = null; int writes = 0;
            var time = new WorldTimeHistory(pair => new BlockingTime(() => saved, bytes => { if (Interlocked.Increment(ref writes) == 1) { entered.Set(); release.WaitOne(); } saved = bytes; }), () => 0);
            try
            {
                string pair = new string('c', 64); time.BeginSession(1); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; }); time.Advance(10); time.EndSession();
                DeathArchiveChecks.Require(entered.WaitOne(3000), "old final save is in flight");
                time.BeginSession(2); time.UsePair(pair); time.Advance(20); time.EndSession();
                release.Set(); time.BeginSession(3); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                DeathArchiveChecks.Require(time.Total == 30, "same-pair session awaiting previous lease must preserve its accepted tail");
            }
            finally { release.Set(); if (!time.Stop(3000)) throw new TimeoutException("time retirement drain"); entered.Dispose(); release.Dispose(); }
        }
        private sealed class BlockingTime : IPreferenceStorage
        {
            private readonly Func<byte[]> read; private readonly Action<byte[]> write;
            internal BlockingTime(Func<byte[]> read, Action<byte[]> write) { this.read = read; this.write = write; }
            public PreferenceReadResult Read() { var value = read(); return new PreferenceReadResult(value == null ? PreferenceReadStatus.Missing : PreferenceReadStatus.Loaded, value, "value", null); }
            public PreferenceWriteResult Write(string identity, byte[] bytes) { write(bytes); return new PreferenceWriteResult(PreferenceWriteStatus.Saved, "value", null); }
            public void Dispose() { }
        }
        private static void FinalFailureIsNotForgotten()
        {
            var time = new WorldTimeHistory(pair => new FailedFinalTime(), () => 0);
            try
            {
                string pair = new string('e', 64); time.BeginSession(1); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; }); time.Advance(50); time.EndSession();
                time.BeginSession(2); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known || time.Error != null; });
                DeathArchiveChecks.Require(!time.Known && time.Error != null && time.CommitUnconfirmed, "final unknown commit keeps pair protected after quick re-entry");
            }
            finally { if (!time.Stop(3000)) throw new TimeoutException("failed-final worker drain"); }
        }
        private sealed class FailedFinalTime : IPreferenceStorage
        {
            public PreferenceReadResult Read() { return new PreferenceReadResult(PreferenceReadStatus.Missing, null, "missing", null); }
            public PreferenceWriteResult Write(string identity, byte[] bytes) { return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure, null, "unconfirmed-final", true, true); }
            public void Dispose() { }
        }
        private static void FinalRetrySuccess()
        {
            var entered = new ManualResetEvent(false); var release = new ManualResetEvent(false); byte[] saved = null; int writes = 0; long now = 0;
            var time = new WorldTimeHistory(_ => new RetryTime(() => saved, bytes =>
            {
                if (Interlocked.Increment(ref writes) == 1) return new PreferenceWriteResult(PreferenceWriteStatus.IoFailure, "missing", "known-failure");
                entered.Set(); release.WaitOne(); saved = bytes; return new PreferenceWriteResult(PreferenceWriteStatus.Saved, "saved", null);
            }), () => now);
            try
            {
                string pair = new string('f', 64); time.BeginSession(1); time.UsePair(pair); DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known; });
                time.Advance(100); now = 15000; time.Poll(); DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Error != null; });
                now = 20000; time.Poll(); DeathArchiveChecks.Require(entered.WaitOne(3000), "retry is in flight before leaving");
                time.EndSession(); release.Set(); time.BeginSession(2); time.UsePair(pair);
                DeathHistoryWorkerChecks.Wait(() => { time.Poll(); return time.Known || time.Error != null; });
                DeathArchiveChecks.Require(time.Known && time.Total == 100 && time.Error == null && !time.CommitUnconfirmed, "successful final retry clears earlier known failure");
            }
            finally { release.Set(); DeathArchiveChecks.Require(time.Stop(3000), "successful retry drain"); entered.Dispose(); release.Dispose(); }
        }
        private sealed class RetryTime : IPreferenceStorage
        {
            private readonly Func<byte[]> read; private readonly Func<byte[], PreferenceWriteResult> write;
            internal RetryTime(Func<byte[]> read, Func<byte[], PreferenceWriteResult> write) { this.read = read; this.write = write; }
            public PreferenceReadResult Read() { byte[] bytes = read(); return new PreferenceReadResult(bytes == null ? PreferenceReadStatus.Missing : PreferenceReadStatus.Loaded, bytes, bytes == null ? "missing" : "saved", null); }
            public PreferenceWriteResult Write(string identity, byte[] bytes) { return write(bytes); }
            public void Dispose() { }
        }
    }
}
