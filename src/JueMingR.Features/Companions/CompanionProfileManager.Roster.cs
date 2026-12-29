using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;

namespace JueMingR.Features.Companions
{
    public sealed partial class CompanionProfileManager
    {
        private bool publicationAllowed, loadAttempted, rosterLoaded;
        private Guid defaultOwner;
        private string loadError, aliasError;
        private HashSet<Guid> unavailable = new HashSet<Guid>();
        private IReadOnlyList<CompanionProfile> profiles = Array.Empty<CompanionProfile>();

        // OwnerId selects the physical destination for creation, never the
        // current player or an existing profile's settings and history scope.
        public Guid OwnerId => Ready ? defaultOwner : Guid.Empty;
        public bool Ready => !disposed && publicationAllowed && rosterLoaded;
        public bool CanCreate => Ready && !Loading && loadError == null && defaultOwner != Guid.Empty;
        public bool Loading { get; private set; }
        public string Error { get; private set; }
        public string LoadError => publicationAllowed ? loadError : null;
        public IReadOnlyList<CompanionProfile> Profiles => profiles;

        public void SetPublicationAllowed(bool allowed)
        {
            if (disposed || publicationAllowed == allowed) return;
            publicationAllowed = allowed;
            // Reusing an installation snapshot must not grant permission to a
            // new player. The host revalidates the player/session before this
            // call; old activation settlement does not read this permission.
            if (allowed && !loadAttempted) LoadRoster();
            RefreshError();
            Refresh();
        }

        // Compatibility until the host switches its session publication gate.
        public void SetOwner(string characterKey) => SetPublicationAllowed(!String.IsNullOrWhiteSpace(characterKey));

        public void RetryLoad()
        {
            if (!disposed && publicationAllowed && loadError != null && !Loading) LoadRoster();
        }

        private void LoadRoster()
        {
            loadAttempted = Loading = true;
            Enqueue(() =>
            {
                try
                {
                    var loaded = archive.LoadShared();
                    Complete(() =>
                    {
                        Loading = false;
                        MergeLoaded(loaded);
                        rosterLoaded = true;
                        RefreshError();
                        Refresh();
                    });
                }
                catch (Exception exception)
                {
                    Complete(() =>
                    {
                        Loading = false;
                        loadError = exception.Message;
                        RefreshError();
                    });
                }
            });
        }

        public void MigrateOwner(string oldKey, string newKey)
        {
            if (String.IsNullOrWhiteSpace(oldKey) || String.IsNullOrWhiteSpace(newKey) || oldKey == newKey) return;
            // A verified native move can preserve an old mapping but cannot
            // publish or reload the shared installation roster.
            Enqueue(() =>
            {
                string error = null;
                try { archive.LinkExistingOwner(oldKey, newKey); }
                catch (Exception exception) { error = exception.Message; }
                Complete(() => { aliasError = error; RefreshError(); });
            });
        }

        private void MergeLoaded(CompanionOwnerArchive loaded)
        {
            defaultOwner = loaded.OwnerId;
            loadError = loaded.Error;
            unavailable = new HashSet<Guid>(loaded.UnavailableProfileIds);
            var claims = new Dictionary<Guid, Guid>();
            // Do not let traversal order authorize an ambiguous live profile
            // or schedule cleanup for one half of a conflicting identity.
            foreach (var profile in loaded.Profiles) RecordClaim(profile.Id, profile.OwnerId);
            foreach (var deletion in loaded.Deletions) RecordClaim(deletion.ProfileId, deletion.OwnerId);
            foreach (var entry in entries.Values)
            {
                Guid id = entry.Profile.Id;
                if (entry.SavedRevision != 0 && !IsDeleting(id) && !claims.ContainsKey(id) && unavailable.Add(id))
                    AddLoadError(id.ToString("N") + "：未能在重新读取时确认原队友档案。");
            }

            foreach (var deletion in loaded.Deletions)
                if (!unavailable.Contains(deletion.ProfileId) && !IsDeleting(deletion.ProfileId)) BeginDeletion(deletion, 0);
            foreach (var profile in loaded.Profiles)
            {
                // Re-reading does not replace newer native bytes or an exact
                // activation. A previously hidden member can become visible.
                if (unavailable.Contains(profile.Id) || IsDeleting(profile.Id) || entries.ContainsKey(profile.Id)) continue;
                try
                {
                    var normalized = validateLoaded?.Invoke(profile) ?? profile;
                    if (normalized.Id != profile.Id || normalized.OwnerId != profile.OwnerId || normalized.Name != profile.Name ||
                        normalized.Revision != profile.Revision || normalized.DataEpoch != profile.DataEpoch)
                        throw new InvalidOperationException("队友档案身份或修订不符。");
                    entries.Add(profile.Id, new Entry
                    {
                        Profile = normalized, Published = true, SavedRevision = profile.Revision,
                        UnnormalizedSource = ReferenceEquals(normalized, profile) ? null : profile
                    });
                }
                catch (Exception exception)
                {
                    unavailable.Add(profile.Id);
                    AddLoadError(profile.Id.ToString("N") + "：" + exception.Message);
                }
            }
            if (unavailable.Count != 0 && loadError == null) AddLoadError("有队友档案未通过读取检查，已保留原件。");
            PublishDeletions();

            void RecordClaim(Guid id, Guid owner)
            {
                if ((claims.TryGetValue(id, out var seen) && seen != owner) ||
                    (entries.TryGetValue(id, out var entry) && entry.Profile.OwnerId != owner) ||
                    (deletions.TryGetValue(id, out var deleting) && deleting.Receipt.OwnerId != owner))
                {
                    if (unavailable.Add(id)) AddLoadError(id.ToString("N") + "：队友档案归属冲突，已隔离这些档案。");
                }
                else claims[id] = owner;
            }
        }

        private void AddLoadError(string message) => loadError = loadError == null ? message : loadError + "；" + message;

        private void RefreshError()
        {
            if (!publicationAllowed) { Error = null; return; }
            var messages = new List<string>();
            if (loadError != null) messages.Add(loadError);
            if (aliasError != null) messages.Add(aliasError);
            bool saveError = false;
            foreach (var entry in entries.Values)
                if (entry.SaveError != null && !IsDeleting(entry.Profile.Id) && !unavailable.Contains(entry.Profile.Id))
                { messages.Add(entry.SaveError); saveError = true; }
            if (saveError) messages.Add("当前队友数据仍保留在内存，尚未确认保存。");
            Error = messages.Count == 0 ? null : String.Join("；", messages);
        }

        private void Refresh()
        {
            if (!Ready) { profiles = Array.Empty<CompanionProfile>(); return; }
            var result = new List<CompanionProfile>();
            foreach (var entry in entries.Values)
                if (entry.Published && !IsDeleting(entry.Profile.Id) && !unavailable.Contains(entry.Profile.Id)) result.Add(entry.Profile);
            result.Sort((a, b) =>
            {
                int order = StringComparer.Ordinal.Compare(a.Name, b.Name);
                if (order == 0) order = a.OwnerId.CompareTo(b.OwnerId);
                return order == 0 ? a.Id.CompareTo(b.Id) : order;
            });
            profiles = result.AsReadOnly();
        }

        private bool TryFindManageable(Guid id, out Entry entry)
        {
            entry = null;
            return Ready && !IsDeleting(id) && !unavailable.Contains(id) && entries.TryGetValue(id, out entry) && entry.Published;
        }

        public bool CanManage(Guid owner, Guid id) => TryFindManageable(id, out var entry) && entry.Profile.OwnerId == owner;
        public CompanionProfile Find(Guid id) => TryFindManageable(id, out var entry) ? entry.Profile : null;

        public CompanionProfile FindName(string name)
        {
            CompanionProfile match = null;
            foreach (var profile in profiles)
                if (String.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (match != null) return null; // A display name cannot select between two identities.
                    match = profile;
                }
            return match;
        }

        public void Add(CompanionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!CanCreate || profile.OwnerId != defaultOwner || profile.Revision != 1 || profile.DataEpoch != 1 ||
                IsDeleting(profile.Id) || unavailable.Contains(profile.Id) || entries.ContainsKey(profile.Id))
                throw new InvalidOperationException("当前无法新建这名队友。");
            if (NameInUse(profile.Name)) throw new InvalidOperationException("共享名单中已有同名队友。");
            var entry = new Entry { Profile = profile, NeedsFirstCommit = true };
            entries.Add(profile.Id, entry);
            QueueSave(entry);
        }
    }
}
