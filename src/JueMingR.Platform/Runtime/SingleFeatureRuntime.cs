using System;
using System.Collections.Generic;

namespace JueMingR.Platform.Runtime
{
    public sealed class SingleFeatureRuntime
    {
        // A feature can throw before setting its own disabled flag. Keep dispatch
        // admission here, independent of the owner's user preference or Enabled.
        private sealed class Registration
        {
            internal readonly IRuntimeFeature Feature;
            internal bool Started, Failed, CleanupFailed;
            internal Registration(IRuntimeFeature feature) { Feature = feature; }
        }

        private readonly IGameSessionProbe sessionProbe;
        private readonly List<Registration> features = new List<Registration>();
        private bool sessionActive, observed, hasLocalFailure;
        private object sessionIdentity;

        public SingleFeatureRuntime(IGameSessionProbe sessionProbe, IRuntimeFeature feature)
        {
            this.sessionProbe = sessionProbe ?? throw new ArgumentNullException(nameof(sessionProbe));
            AddFeature(feature);
        }

        public long Generation { get; private set; }
        public bool HasFailed { get; private set; }
        // This is identity retention for an existing return/receipt, never an
        // action permit. The generation is retired only at a real session edge.
        public bool HasRetainedSession { get { return sessionActive; } }
        public Exception CleanupFailure { get; private set; }
        // Null owner identifies the common session probe. Diagnostics observe
        // failures only and cannot interrupt another owner's cleanup.
        public Action<IRuntimeFeature, string, Exception, Exception> FailureReporter { private get; set; }

        public void AddFeature(IRuntimeFeature feature)
        {
            if (observed) throw new InvalidOperationException("Runtime composition is frozen before its first observation.");
            if (feature == null) throw new ArgumentNullException(nameof(feature));
            if (Find(feature) != null) throw new ArgumentException("Feature already attached.");
            features.Add(new Registration(feature));
        }

        private Registration Find(IRuntimeFeature feature)
        {
            foreach (var entry in features)
                if (ReferenceEquals(entry.Feature, feature)) return entry;
            return null;
        }

        public bool IsSessionActive { get { return sessionActive && !HasFailed; } }

        // Host callbacks (including preference pumps) share the same admission
        // decision as Update. A stopped owner must not be called via a side door.
        public bool IsFeatureFailed(IRuntimeFeature feature)
        { return HasFailed || hasLocalFailure && Find(feature)?.Failed == true; }

        public void FailFeature(IRuntimeFeature feature, string phase, Exception error)
        {
            var entry = Find(feature);
            if (entry == null) throw new ArgumentException("Feature not attached.", nameof(feature));
            Stop(entry, phase, error);
        }

        public void Update(ulong updateTick)
        {
            observed = true;
            bool active;
            object identity;
            try
            {
                active = sessionProbe.IsSessionActive;
                var identified = sessionProbe as IGameSessionIdentityProbe;
                identity = !active ? null : identified == null ? sessionProbe : identified.SessionIdentity;
                if (active && identity == null) throw new InvalidOperationException("Active session has no identity.");
            }
            catch (Exception error)
            {
                if (!HasFailed)
                {
                    FailClosed();
                    Report(null, "session-probe", error, CleanupFailure);
                }
                // Unknown identity proves neither an edge nor permission to
                // pump a return. Keep the last trusted identity until observed.
                return;
            }

            if (!active || sessionActive && !ReferenceEquals(identity, sessionIdentity)) InvalidateSession();
            if (!active || HasFailed && !sessionActive) return;

            if (!sessionActive)
            {
                sessionActive = true;
                sessionIdentity = identity;
                Generation = checked(Generation + 1);
                foreach (var entry in features)
                {
                    if (entry.Failed) continue;
                    entry.Started = true;
                    try { entry.Feature.OnSessionStarted(); }
                    catch (Exception error) { Stop(entry, "session-start", error); }
                }
            }

            foreach (var entry in features)
            {
                if (!entry.Started) continue;
                if (entry.Failed)
                {
                    // An existing native loan/receipt can outlive either a local
                    // or common failure. Never admit a new generation to this owner.
                    var cleanup = entry.Feature as IRuntimeFailureCleanup;
                    if (cleanup == null || entry.CleanupFailed) continue;
                    try { cleanup.UpdateFailureCleanup(updateTick); }
                    catch (Exception error)
                    {
                        entry.CleanupFailed = true;
                        if (CleanupFailure == null) CleanupFailure = error;
                        Report(entry.Feature, "return", error, null);
                    }
                    continue;
                }
                try { entry.Feature.Update(updateTick); }
                catch (Exception error) { Stop(entry, "update", error); }
            }
        }

        public void InvalidateSession()
        {
            if (!sessionActive) return;
            sessionActive = false; sessionIdentity = null;
            foreach (var entry in features)
            {
                if (!entry.Started) continue;
                entry.Started = false;
                try { entry.Feature.OnSessionEnded(); }
                catch (Exception error)
                {
                    if (CleanupFailure == null) CleanupFailure = error;
                    Stop(entry, "session-end", error);
                }
            }
        }

        public void FailClosed()
        {
            if (HasFailed) return;
            // Withdraw admission before callbacks: a reentrant command cannot
            // start work while another owner is still returning its native loan.
            HasFailed = true;
            observed = true;
            foreach (var entry in features) Stop(entry, "runtime-stop", null);
        }

        private void Stop(Registration entry, string phase, Exception error)
        {
            Exception cleanup = null;
            if (!entry.Failed)
            {
                hasLocalFailure = entry.Failed = true;
                try { entry.Feature.FailClosed(); }
                catch (Exception exception)
                {
                    cleanup = exception;
                    if (CleanupFailure == null) CleanupFailure = exception;
                }
            }
            if (error != null || cleanup != null) Report(entry.Feature, phase, error ?? cleanup, error == null ? null : cleanup);
        }

        private void Report(IRuntimeFeature feature, string phase, Exception error, Exception cleanup)
        {
            try { FailureReporter?.Invoke(feature, phase, error, cleanup); }
            catch (Exception) { /* A failed observer has no authority over dispatch or cleanup. */ }
        }
    }
}
