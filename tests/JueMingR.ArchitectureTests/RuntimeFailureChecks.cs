using System;
using System.Collections.Generic;
using JueMingR.Platform.Runtime;

namespace JueMingR.ArchitectureTests
{
    internal static class RuntimeFailureChecks
    {
        internal static void Check(List<string> failures)
        {
            Run(failures, "terminal shared runtime", Terminal);
            Run(failures, "unobservable session retains existing cleanup", UnknownIdentity);
            Run(failures, "independent failure cleanup preserves errors", IndependentCleanup);
            Run(failures, "local feature failure stays local", LocalFailure);
            Run(failures, "pre-session failure cannot activate", BeforeSession);
            Run(failures, "retired owner cannot retry faulty business", Retired);
            Run(failures, "partial startup remains local", PartialStartup);
            Run(failures, "probe preserves original exception", ProbeEvidence);
        }
        private static void Terminal()
        {
            var probe = new Probe(); var feature = new Feature(); var runtime = new SingleFeatureRuntime(probe, feature);
            runtime.Update(0); long generation = runtime.Generation;
            probe.Throw = true; runtime.Update(1); probe.Throw = false;
            runtime.Update(2); probe.SessionIdentity = new object(); runtime.Update(3);
            if (runtime.IsSessionActive || runtime.Generation != generation || feature.Starts != 1)
                throw new InvalidOperationException("core observation failure must reject later session activation, including a different world");
            if (feature.Ends != 1 || feature.Failures == 0) throw new InvalidOperationException("core failure preserves exact session-end and feature cleanup responsibilities");
        }
        private static void UnknownIdentity()
        {
            var probe = new Probe(); var feature = new Feature(); var runtime = new SingleFeatureRuntime(probe, feature);
            runtime.Update(0); long generation = runtime.Generation;
            probe.Throw = true; runtime.Update(1); runtime.Update(2);
            Require(runtime.HasFailed && !runtime.IsSessionActive && runtime.HasRetainedSession && feature.Ends == 0 && feature.Cleanups == 0,
                "an observation exception revokes admission but proves neither session end nor permission to return");
            probe.Throw = false; runtime.Update(3);
            Require(feature.Cleanups == 1 && feature.Updates == 1 && runtime.Generation == generation,
                "same identity resumes only existing cleanup, never normal business Update");
            probe.SessionIdentity = new object(); runtime.Update(4); runtime.Update(5);
            Require(feature.Ends == 1 && feature.Cleanups == 1 && feature.Starts == 1 && !runtime.HasRetainedSession,
                "confirmed different identity retires the old responsibility once and cannot start a successor");
        }
        private static void IndependentCleanup()
        {
            var first = new Feature { ThrowFail = true, ThrowCleanup = true }; var other = new Feature();
            var runtime = new SingleFeatureRuntime(new Probe(), first); runtime.AddFeature(other); runtime.Update(0);
            runtime.FailClosed(); runtime.FailClosed();
            Require(first.Failures == 1 && other.Failures == 1 && runtime.CleanupFailure != null,
                "one throwing fail callback cannot skip a later owner or hide incomplete cleanup");
            runtime.Update(1); runtime.Update(2);
            Require(first.Cleanups == 1 && other.Cleanups == 2 && first.Updates == 1 && other.Updates == 1,
                "throwing return work is not blindly retried while independent existing cleanup still runs");
        }
        private static void LocalFailure()
        {
            var first = new Feature { ThrowUpdate = true }; var other = new Feature();
            var runtime = new SingleFeatureRuntime(new Probe(), first); runtime.AddFeature(other); runtime.Update(0); runtime.Update(1);
            Require(!runtime.HasFailed && runtime.IsSessionActive && first.Failures == 1 && other.Updates == 2,
                "feature-owned failure cannot become a common terminal failure or stop another feature");
        }
        private static void Retired()
        {
            var probe = new Probe();
            var broken = new Feature { ThrowUpdate = true, ThrowFail = true }; var other = new Feature();
            var runtime = new SingleFeatureRuntime(probe, broken); runtime.AddFeature(other);
            int reports = 0; Exception primary = null, cleanup = null;
            runtime.FailureReporter = (owner, phase, error, secondary) =>
            {
                if (owner == broken && phase == "update") { reports++; primary = error; cleanup = secondary; }
                throw new InvalidOperationException("broken observer");
            };
            for (ulong tick = 0; tick < 1000; tick++) runtime.Update(tick);
            Require(reports == 1 && primary == broken.Error && cleanup == runtime.CleanupFailure && cleanup != null,
                "retain both real causes, regardless of diagnostic failure");
            Require(runtime.IsFeatureFailed(broken) && !runtime.IsFeatureFailed(other) && broken.UpdateCalls == 1 &&
                broken.Failures == 1 && broken.Cleanups == 999 && other.Updates == 1000,
                "a broken fail callback cannot cause per-tick retries or suppress authorized returns");
            probe.SessionIdentity = new object(); runtime.Update(1000); runtime.FailClosed();
            Require(broken.Ends == 1 && broken.Starts == 1 && broken.Failures == 1 && broken.Cleanups == 999 && other.Starts == 2,
                "real edge retires the old cleanup once and never starts it on another owner");
        }
        private static void PartialStartup()
        {
            var first = new Feature { ThrowStart = true }; var second = new Feature(); var third = new Feature();
            var runtime = new SingleFeatureRuntime(new Probe(), first); runtime.AddFeature(second); runtime.AddFeature(third);
            runtime.FailFeature(second, "poll", second.Error);
            runtime.Update(0); runtime.Update(1); runtime.InvalidateSession();
            Require(first.Starts == 1 && first.UpdateCalls == 0 && first.Ends == 1 && first.Failures == 1 &&
                second.Starts == 0 && second.UpdateCalls == 0 && second.Ends == 0 && second.Cleanups == 0 &&
                third.Updates == 2 && third.Ends == 1, "no update after a partial start or invented pre-session cleanup");
        }
        private static void ProbeEvidence()
        {
            var probe = new Probe { Throw = true }; var owner = new Feature();
            var runtime = new SingleFeatureRuntime(probe, owner); int reports = 0;
            runtime.FailureReporter = (feature, phase, error, cleanup) =>
            { if (feature == null && phase == "session-probe" && error == probe.Error) reports++; };
            runtime.Update(0); runtime.Update(1);
            Require(runtime.HasFailed && reports == 1 && owner.Failures == 1, "retain the original common cause exactly once");
        }
        private static void BeforeSession()
        {
            var probe = new Probe(); var feature = new Feature(); var runtime = new SingleFeatureRuntime(probe, feature);
            runtime.FailClosed(); runtime.Update(0); probe.SessionIdentity = new object(); runtime.Update(1);
            Require(!runtime.IsSessionActive && runtime.Generation == 0 && feature.Starts == 0 && feature.Ends == 0 && feature.Cleanups == 0,
                "failure before first observation creates no session or invented cleanup baseline");
        }
        private static void Require(bool condition, string message)
        { if (!condition) throw new InvalidOperationException(message); }
        private static void Run(List<string> failures, string name, Action check)
        {
            try
            {
                check();
            }
            catch (Exception e) { failures.Add(name + ": " + e.Message); }
        }
        private sealed class Probe : IGameSessionIdentityProbe
        {
            internal readonly Exception Error = new InvalidOperationException("controlled core observation fault");
            internal bool Throw;
            public bool IsSessionActive { get { if (Throw) throw Error; return true; } }
            public object SessionIdentity { get; set; } = new object();
        }
        private sealed class Feature : IRuntimeFeature, IRuntimeFailureCleanup
        {
            internal int Starts, Ends, Failures, Updates, Cleanups;
            internal bool ThrowFail, ThrowUpdate, ThrowCleanup, ThrowStart;
            internal int UpdateCalls;
            internal readonly Exception Error = new InvalidOperationException("controlled local update failure");
            private bool failed;
            public bool Enabled { get { return !failed; } }
            public void OnSessionStarted() { Starts++; if (ThrowStart) throw Error; }
            public void OnSessionEnded() { Ends++; }
            public void Update(ulong tick) { UpdateCalls++; if (failed) return; Updates++; if (ThrowUpdate) throw Error; }
            public void FailClosed() { Failures++; if (ThrowFail) throw new InvalidOperationException("controlled failure cleanup fault"); failed = true; }
            public void UpdateFailureCleanup(ulong tick) { Cleanups++; if (ThrowCleanup) throw new InvalidOperationException("controlled return fault"); }
        }
    }
}
