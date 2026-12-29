using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JueMingR.Platform.Companions;

namespace JueMingR.Features.Companions
{
    // Game-thread semantic owner. One background worker performs mechanical I/O;
    // completion never replaces a newer in-memory resource revision with disk data.
    public sealed partial class CompanionProfileManager : IDisposable
    {
        private sealed class Entry
        {
            internal CompanionProfile Profile;
            // A legacy weapon choice can be filtered for gameplay without a
            // write. Only those entries need a separate on-disk rename source.
            internal CompanionProfile UnnormalizedSource;
            internal bool Published;
            internal long SavedRevision;
            internal long Activation;
            internal string SaveError;
            internal CompanionRename Rename;
            internal SettingReceipt[] Settings;
            // Set before the first queued save, then owned by the worker. A
            // second write can start before Pump receives the first receipt.
            internal bool NeedsFirstCommit;
        }
        private sealed class SettingReceipt
        {
            internal long Revision, Completed;
            internal bool Succeeded;
        }
        private static readonly int SettingCount = Enum.GetValues(typeof(CompanionSetting)).Length;
        private readonly ICompanionArchive archive;
        private readonly Func<CompanionProfile, CompanionProfile> validateLoaded;
        private readonly Dictionary<Guid, Entry> entries = new Dictionary<Guid, Entry>();
        private readonly object gate = new object();
        private readonly Queue<Action> work = new Queue<Action>();
        private readonly Queue<Action> completions = new Queue<Action>();
        private readonly Dictionary<Guid, CompanionProfile> pending = new Dictionary<Guid, CompanionProfile>();
        private Task worker;
        private bool running, disposed;
        private long nextActivation;
        public CompanionProfileManager(ICompanionArchive archive, Func<CompanionProfile, CompanionProfile> validateLoaded = null)
        {
            this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
            this.validateLoaded = validateLoaded;
        }
        public CompanionProfile FindActivated(Guid id, long generation)
        { return OwnsActivation(id, generation) ? entries[id].Profile : null; }
        public void Update(CompanionProfile profile, long activation = 0)
        {
            Entry entry;
            if (disposed || IsDeleting(profile.Id) || !entries.TryGetValue(profile.Id, out entry) ||
                entry.Rename != null || profile.OwnerId != entry.Profile.OwnerId || profile.Name != entry.Profile.Name ||
                profile.Revision <= entry.Profile.Revision || profile.DataEpoch < entry.Profile.DataEpoch)
                throw new InvalidOperationException("队友人物修订已失效。");
            // New commands require the shared membership and the host's current
            // publication permission. Accepted recall keeps its exact activation.
            if (activation != 0 ? entry.Activation != activation : !Ready || unavailable.Contains(profile.Id))
                throw new InvalidOperationException("队友实例已失效。");
            if (entry.Activation != 0 && profile.DataEpoch != entry.Profile.DataEpoch &&
                (activation == 0 || entry.SavedRevision != entry.Profile.Revision))
                throw new InvalidOperationException("请先收回队友再清空配置。");
            if (entry.Settings != null)
                for (int i = 0; i < entry.Settings.Length; i++)
                {
                    var receipt = entry.Settings[i];
                    if (receipt != null && (profile.DataEpoch != entry.Profile.DataEpoch || profile.Name != entry.Profile.Name ||
                        profile.SettingValue((CompanionSetting)i) != entry.Profile.SettingValue((CompanionSetting)i)))
                        receipt.Revision = profile.Revision;
                }
            // An ordinary revision persists the live preferences. Renaming
            // stays blocked until that exact revision has been acknowledged.
            entry.UnnormalizedSource = null;
            entry.Profile = profile; Refresh(); QueueSave(entry);
        }
        public bool TryReserve(Guid id, out long generation)
        {
            generation = 0;
            if (!TryFindManageable(id, out var entry) || entry.Rename != null || entry.Profile.PermanentlyDead ||
                entry.SavedRevision != entry.Profile.Revision || entry.Activation != 0) return false;
            entry.Activation = generation = checked(++nextActivation); return true;
        }
        public bool TryRenewActivation(CompanionProfile profile, long previous, out long generation)
        {
            generation = 0;
            // Native softcore respawn continues the same body and lease even
            // while its latest capture is pending. Only a fresh Join needs a
            // saved roster entry; renewal never exposes an unreserved interval.
            if (disposed || profile == null || profile.PermanentlyDead || !OwnsActivation(profile.Id, previous) ||
                !ReferenceEquals(entries[profile.Id].Profile, profile)) return false;
            entries[profile.Id].Activation = generation = checked(++nextActivation);
            return true;
        }

        public bool OwnsActivation(Guid id, long generation)
        { Entry entry; return generation > 0 && !IsDeleting(id) && entries.TryGetValue(id, out entry) && entry.Activation == generation; }
        public void Release(Guid id, long generation)
        { Entry entry; if (generation > 0 && entries.TryGetValue(id, out entry) && entry.Activation == generation) entry.Activation = 0; }
        public bool IsSaved(Guid id)
        { Entry entry; return entries.TryGetValue(id, out entry) && entry.SavedRevision == entry.Profile.Revision; }
        // A coalesced newer save does not acknowledge the particular body
        // snapshot that a prepared native request was admitted against.
        public bool IsRevisionSaved(CompanionProfile expected) => expected != null && !IsDeleting(expected.Id) &&
            entries.TryGetValue(expected.Id, out var entry) && ReferenceEquals(entry.Profile, expected) && entry.SavedRevision == expected.Revision;
        public long SettingRevision(Guid id, CompanionSetting setting)
        {
            if (!TryFindManageable(id, out var entry)) return 0;
            // Observation starts with an actual key press. Unbound and unused
            // switches get no per-profile tracking or per-frame roster work.
            if (entry.Settings == null) entry.Settings = new SettingReceipt[SettingCount];
            int i = (int)setting;
            if (entry.Settings[i] == null) entry.Settings[i] = new SettingReceipt { Revision = entry.Profile.Revision };
            return entry.Settings[i].Revision;
        }
        public long CompletedSettingRevision(Guid id, CompanionSetting setting, out bool succeeded)
        {
            SettingReceipt receipt = TryFindManageable(id, out var entry) ? entry.Settings?[(int)setting] : null;
            succeeded = receipt?.Succeeded == true;
            return receipt?.Completed ?? 0;
        }
        public bool PathLineUnconfirmed(Guid id) => archive.PathLineUnconfirmed(id);

        private static void CompleteSettings(Entry entry, long writtenRevision, bool succeeded, bool displayFailed = false)
        {
            if (entry.Settings == null) return;
            for (int i = 0; i < entry.Settings.Length; i++)
            {
                var receipt = entry.Settings[i];
                // A coalesced inventory/other-setting write also contains this
                // value. A newer change to this same setting supersedes it.
                // Keep its first outcome so a later retry cannot replay a failure.
                if (receipt == null || receipt.Revision > writtenRevision || receipt.Completed == receipt.Revision) continue;
                receipt.Completed = receipt.Revision;
                receipt.Succeeded = succeeded && (!displayFailed || i != (int)CompanionSetting.PathLine);
            }
        }
        public bool SaveFailed(Guid id)
        { Entry entry; return entries.TryGetValue(id, out entry) && entry.SaveError != null; }
        public string SaveError(Guid id)
        { Entry entry; return entries.TryGetValue(id, out entry) ? entry.SaveError : null; }
        public void RetrySave(Guid id)
        {
            if (TryFindManageable(id, out var entry) && entry.SaveError != null) QueueSave(entry);
        }
        public void RetryActivatedSave(Guid id, long generation)
        {
            if (OwnsActivation(id, generation) && entries[id].SaveError != null) QueueSave(entries[id]);
        }
        public void Pump()
        {
            while (true)
            {
                Action completion;
                lock (gate) { if (completions.Count == 0) break; completion = completions.Dequeue(); }
                completion();
            }
        }
        private void QueueSave(Entry entry)
        {
            var profile = entry.Profile;
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(CompanionProfileManager));
                bool scheduled = pending.ContainsKey(profile.Id); pending[profile.Id] = profile;
                if (!scheduled) work.Enqueue(() => SavePending(profile.Id, entry));
                StartWorker();
            }
        }
        private void SavePending(Guid id, Entry expected)
        {
            CompanionProfile candidate;
            lock (gate) { candidate = pending[id]; pending.Remove(id); }
            try
            {
                if (expected.NeedsFirstCommit)
                {
                    archive.Create(candidate);
                    expected.NeedsFirstCommit = false;
                }
                else archive.SaveExisting(candidate);
                bool displayFailed = PathLineUnconfirmed(id);
                Complete(() =>
                {
                    if (IsDeleting(id) || !entries.TryGetValue(id, out var entry) || !ReferenceEquals(entry, expected)) return;
                    entry.SavedRevision = Math.Max(entry.SavedRevision, candidate.Revision);
                    CompleteSettings(entry, candidate.Revision, true, displayFailed);
                    entry.Published = true; entry.SaveError = null;
                    RefreshError(); Refresh();
                });
            }
            catch (Exception exception)
            {
                // Keep the latest native bytes even after recall. A failed disk
                // write is never permission to reload an older bag or grant a kit.
                Complete(() =>
                {
                    if (!IsDeleting(id) && entries.TryGetValue(id, out var entry) && ReferenceEquals(entry, expected))
                    {
                        entry.SaveError = exception.Message;
                        CompleteSettings(entry, candidate.Revision, false);
                        // A failed first commit is a visible recoverable draft,
                        // never an activatable character or a second starter kit.
                        entry.Published = true; Refresh();
                    }
                    RefreshError();
                });
            }
        }
        private void Enqueue(Action action)
        { lock (gate) { if (disposed) return; work.Enqueue(action); StartWorker(); } }
        private void Complete(Action action) { lock (gate) completions.Enqueue(action); }
        private void StartWorker()
        { if (!running) { running = true; worker = Task.Run((Action)Drain); } }
        private void Drain()
        {
            while (true)
            {
                Action action;
                lock (gate) { if (work.Count == 0) { running = false; return; } action = work.Dequeue(); }
                action();
            }
        }
        public void Dispose()
        {
            Task final;
            lock (gate) { if (disposed) return; disposed = true; final = worker; }
            // Only the final host shutdown joins the worker. Update/Draw and
            // individual recall never wait for disk or block another actor.
            if (final != null) final.GetAwaiter().GetResult();
            Pump(); archive.Dispose();
        }
    }
}
