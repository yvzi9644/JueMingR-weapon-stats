using System;
using JueMingR.Platform.Persistence;
using JueMingR.Platform.Settings;

namespace JueMingR.Features
{
    // Each settings owner retains its value, command sequence and Poll. A
    // page opening may replace only that owner's retired document worker.
    internal sealed class SettingsReadLease<T>
    {
        private readonly Func<DocumentWorker<T>> open;
        private readonly bool verifyWrites;
        private readonly object lifetime = new object();
        private bool retiring, stopped;
        private string identity;
        internal bool Available { get; private set; }
        internal bool IdentityChanged { get; private set; }
        internal SettingsReadLease(Func<IPreferenceStorage> reopen,
            Func<IPreferenceStorage, DocumentWorker<T>> create, bool verifyWrites = false)
        {
            if (reopen != null) open = () => create(reopen());
            this.verifyWrites = verifyWrites;
        }

        internal bool Request(DocumentWorker<T> worker)
        {
            if (!Available) return false;
            lock (lifetime)
            {
                if (stopped || retiring) return false;
                worker.BeginStop();
                Available = false;
                retiring = true;
                return true;
            }
        }

        internal bool TryTake(ref DocumentWorker<T> worker, out DocumentResult<T> result)
        {
            result = null;
            if (retiring)
            {
                if (!worker.IsFinished) return false;
                lock (lifetime)
                {
                    if (stopped) return false;
                    worker = open();
                    retiring = false;
                }
            }
            if (!worker.TryTake(out result)) return false;
            Available = false;
            if (result.Success)
            {
                // A successful parse alone cannot authorize a different or
                // deleted file. Retain the last confirmed identity on failure.
                IdentityChanged = result.CommandId == 0 && identity != null && result.StorageIdentity != identity;
                if (!IdentityChanged) identity = result.StorageIdentity;
            }
            else if (open != null && !result.CommitUnconfirmed && !IdentityChanged)
            {
                Available = result.InitialReadUnavailable && Recoverable(result.Error) ||
                    verifyWrites && result.CommandId > 0 && identity != null && Recoverable(result.Error);
            }
            return true;
        }

        private static bool Recoverable(string error)
        {
            switch (error)
            {
                case "another-writer": case "data-root-access-denied": case "data-root-io-failure":
                case "document-read-access-denied": case "document-read-io-failure": case "document-read-busy":
                case "document-write-access-denied": case "document-write-busy": case "document-disk-full":
                case "document-write-io-failure": case "document-directory-missing": return true;
                default: return false;
            }
        }

        internal bool Stop(ref DocumentWorker<T> worker, int milliseconds, Func<T, T> final = null)
        {
            DocumentWorker<T> current;
            lock (lifetime) { stopped = true; current = worker; }
            return current.Stop(milliseconds, final);
        }
    }
}
