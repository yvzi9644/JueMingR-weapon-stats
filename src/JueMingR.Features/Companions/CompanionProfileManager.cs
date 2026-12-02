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
            internal bool Published;
            internal long SavedRevision;
            internal long Activation;
            internal string SaveError;
            internal SettingReceipt[] Settings;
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
        private readonly Dictionary<string, Guid> owners = new Dictionary<string, Guid>(StringComparer.Ordinal);
        private readonly Dictionary<Guid, string> ownerErrors = new Dictionary<Guid, string>();
        private readonly object gate = new object();
        private readonly Queue<Action> work = new Queue<Action>();
        private readonly Queue<Action> completions = new Queue<Action>();
        private readonly Dictionary<Guid, CompanionProfile> pending = new Dictionary<Guid, CompanionProfile>();
        private Task worker;
        private bool running, disposed;
        private string ownerKey;
        private long ownerRequest;
        private long nextActivation;
        private IReadOnlyList<CompanionProfile> profiles = new CompanionProfile[0];
        public CompanionProfileManager(ICompanionArchive archive, Func<CompanionProfile, CompanionProfile> validateLoaded = null)
        {
            this.archive = archive ?? throw new ArgumentNullException(nameof(archive));
            this.validateLoaded = validateLoaded;
        }
        public Guid OwnerId { get; private set; }
        public bool Ready { get { return OwnerId != Guid.Empty; } }
        public string Error { get; private set; }
        public string LoadError { get; private set; }
        public bool Loading { get; private set; }
        public IReadOnlyList<CompanionProfile> Profiles { get { return profiles; } }
        public void RetryLoad()
        {
            if (!disposed && ownerKey != null && LoadError != null && !Loading) LoadOwner();
        }

        public void SetOwner(string characterKey)
        {
            if (disposed || String.Equals(ownerKey, characterKey, StringComparison.Ordinal)) return;
            ownerKey = characterKey; ownerRequest++; OwnerId = Guid.Empty; profiles = new CompanionProfile[0];
            Error = LoadError = null; Loading = false;
            if (String.IsNullOrWhiteSpace(characterKey)) return;
            Guid known;
            if (owners.TryGetValue(characterKey, out known)) { OwnerId = known; RefreshError(); Refresh(); return; }
            LoadOwner();
        }

        private void LoadOwner()
        {
            Loading = true;
            string requested = ownerKey;
            long request = ++ownerRequest;
            Enqueue(() =>
            {
                try
                {
                    var loaded = archive.LoadOwner(requested);
                    Complete(() =>
                    {
                        MergeLoaded(requested, loaded);
                        if (ownerRequest == request)
                        { Loading = false; OwnerId = loaded.OwnerId; RefreshError(); Refresh(); }
                    });
                }
                catch (Exception exception)
                {
                    Complete(() =>
                    {
                        if (ownerRequest != request) return;
                        Loading = false;
                        LoadError = exception.Message;
                        if (Ready) ownerErrors[OwnerId] = LoadError;
                        RefreshError();
                    });
                }
            });
        }

        public void MigrateOwner(string oldKey, string newKey)
        {
            if (String.IsNullOrWhiteSpace(oldKey) || String.IsNullOrWhiteSpace(newKey) || oldKey == newKey) return;
            // Only a successful native local/cloud move supplies this pair. Names
            // and coincidentally equal inventory bytes never establish ownership.
            Enqueue(() =>
            {
                try
                {
                    var source = archive.LoadOwner(oldKey); archive.LinkOwner(newKey, source.OwnerId);
                    Complete(() =>
                    {
                        // A menu-time migration can precede the first SetOwner.
                        // Cache the loaded profiles and errors with the alias;
                        // a known-key fast path must not hide the actual roster.
                        MergeLoaded(oldKey, source); owners[newKey] = source.OwnerId;
                        if (ownerKey == oldKey || ownerKey == newKey) OwnerId = source.OwnerId;
                        if (OwnerId == source.OwnerId) { RefreshError(); Refresh(); }
                    });
                }
                catch (Exception exception)
                { Complete(() => { if (ownerKey == oldKey || ownerKey == newKey) Error = exception.Message; }); }
            });
        }

        private void MergeLoaded(string key, CompanionOwnerArchive loaded)
        {
            owners[key] = loaded.OwnerId; ownerErrors[loaded.OwnerId] = loaded.Error;
            foreach (var deletion in loaded.Deletions)
                if (!IsDeleting(deletion.ProfileId)) BeginDeletion(deletion, 0);
            foreach (var profile in loaded.Profiles)
                // The game-thread owner may already contain a later unsaved
                // resource revision. Loading an alias must never replace it.
                if (!IsDeleting(profile.Id) && !entries.ContainsKey(profile.Id))
                    entries.Add(profile.Id, new Entry { Profile = validateLoaded?.Invoke(profile) ?? profile, Published = true, SavedRevision = profile.Revision });
        }
        private void RefreshError()
        {
            if (Ready) { ownerErrors.TryGetValue(OwnerId, out var loadError); LoadError = loadError; }
            var messages = new List<string>();
            if (LoadError != null) messages.Add(LoadError);
            bool saveError = false;
            foreach (var entry in entries.Values)
                if (entry.Profile.OwnerId == OwnerId && entry.SaveError != null && !IsDeleting(entry.Profile.Id))
                { messages.Add(entry.SaveError); saveError = true; }
            if (saveError) messages.Add("当前人物数据保留在内存，请重试保存。");
            Error = messages.Count == 0 ? null : String.Join("；", messages);
        }

        public CompanionProfile Find(Guid id)
        { Entry entry; return !IsDeleting(id) && entries.TryGetValue(id, out entry) && entry.Profile.OwnerId == OwnerId ? entry.Profile : null; }
        public CompanionProfile FindActivated(Guid id, long generation)
        { return OwnsActivation(id, generation) ? entries[id].Profile : null; }
        public CompanionProfile FindName(string name)
        {
            foreach (var entry in entries.Values)
                if (entry.Profile.OwnerId == OwnerId && String.Equals(entry.Profile.Name, name, StringComparison.OrdinalIgnoreCase)) return entry.Profile;
            return null;
        }
        public void Add(CompanionProfile profile)
        {
            if (!Ready || Loading || LoadError != null || profile.OwnerId != OwnerId || IsDeleting(profile.Id) || entries.ContainsKey(profile.Id))
                throw new InvalidOperationException("当前创建者不可创建此人物。");
            if (NameInUse(profile.Name)) throw new InvalidOperationException("已有此人物。");
            entries.Add(profile.Id, new Entry { Profile = profile }); QueueSave(profile);
        }
        public void Update(CompanionProfile profile, long activation = 0)
        {
            Entry entry;
            if (IsDeleting(profile.Id) || !entries.TryGetValue(profile.Id, out entry) || profile.OwnerId != entry.Profile.OwnerId || profile.Revision <= entry.Profile.Revision || profile.DataEpoch < entry.Profile.DataEpoch)
                throw new InvalidOperationException("队友人物修订已失效。");
            // Normal commands require the published owner. An accepted recall
            // keeps only its exact activation through a character change.
            if (activation != 0 ? entry.Activation != activation : profile.OwnerId != OwnerId)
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
            entry.Profile = profile; Refresh(); QueueSave(profile);
        }
        public bool TryReserve(Guid id, out long generation)
        {
            generation = 0; Entry entry;
            if (IsDeleting(id) || !entries.TryGetValue(id, out entry) || entry.Profile.OwnerId != OwnerId || entry.Profile.PermanentlyDead || entry.SavedRevision == 0 || entry.Activation != 0) return false;
            entry.Activation = generation = checked(++nextActivation); return true;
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
            if (IsDeleting(id) || !entries.TryGetValue(id, out var entry) || entry.Profile.OwnerId != OwnerId) return 0;
            // Observation starts with an actual key press. Unbound and unused
            // switches get no per-profile tracking or per-frame roster work.
            if (entry.Settings == null) entry.Settings = new SettingReceipt[SettingCount];
            int i = (int)setting;
            if (entry.Settings[i] == null) entry.Settings[i] = new SettingReceipt { Revision = entry.Profile.Revision };
            return entry.Settings[i].Revision;
        }
        public long CompletedSettingRevision(Guid id, CompanionSetting setting, out bool succeeded)
        {
            SettingReceipt receipt = !IsDeleting(id) && entries.TryGetValue(id, out var entry) && entry.Profile.OwnerId == OwnerId
                ? entry.Settings?[(int)setting] : null;
            succeeded = receipt?.Succeeded == true;
            return receipt?.Completed ?? 0;
        }
        private static void CompleteSettings(Entry entry, long writtenRevision, bool succeeded)
        {
            if (entry.Settings == null) return;
            foreach (var receipt in entry.Settings)
            {
                // A coalesced inventory/other-setting write also contains this
                // value. A newer change to this same setting supersedes it.
                // Keep its first outcome so a later retry cannot replay a failure.
                if (receipt == null || receipt.Revision > writtenRevision || receipt.Completed == receipt.Revision) continue;
                receipt.Completed = receipt.Revision;
                receipt.Succeeded = succeeded;
            }
        }
        public bool SaveFailed(Guid id)
        { Entry entry; return entries.TryGetValue(id, out entry) && entry.SaveError != null; }
        public string SaveError(Guid id)
        { Entry entry; return entries.TryGetValue(id, out entry) ? entry.SaveError : null; }
        public void RetrySave(Guid id)
        { var profile = Find(id); if (profile != null) QueueSave(profile); }
        public void Pump()
        {
            while (true)
            {
                Action completion;
                lock (gate) { if (completions.Count == 0) break; completion = completions.Dequeue(); }
                completion();
            }
        }
        private void Refresh()
        {
            var result = new List<CompanionProfile>();
            foreach (var entry in entries.Values)
                if (entry.Published && entry.Profile.OwnerId == OwnerId && !IsDeleting(entry.Profile.Id)) result.Add(entry.Profile);
            result.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name)); profiles = result.AsReadOnly();
        }
        private void QueueSave(CompanionProfile profile)
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException(nameof(CompanionProfileManager));
                bool scheduled = pending.ContainsKey(profile.Id); pending[profile.Id] = profile;
                if (!scheduled) work.Enqueue(() => SavePending(profile.Id));
                StartWorker();
            }
        }
        private void SavePending(Guid id)
        {
            CompanionProfile candidate;
            lock (gate) { candidate = pending[id]; pending.Remove(id); }
            try
            {
                archive.Save(candidate);
                Complete(() =>
                {
                    Entry entry;
                    if (IsDeleting(id) || !entries.TryGetValue(id, out entry)) return;
                    entry.SavedRevision = Math.Max(entry.SavedRevision, candidate.Revision);
                    CompleteSettings(entry, candidate.Revision, true);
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
                    Entry entry;
                    if (!IsDeleting(id) && entries.TryGetValue(id, out entry))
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
