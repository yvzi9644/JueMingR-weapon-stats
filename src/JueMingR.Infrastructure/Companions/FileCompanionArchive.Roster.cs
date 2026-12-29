using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JueMingR.Platform.Companions;

namespace JueMingR.Infrastructure.Companions
{
    public sealed partial class FileCompanionArchive
    {
        private const int OwnerBytes = 16;
        private const string DefaultOwnerFile = "shared-owner.bin";
        private static readonly string[] RosterSuffixes = { ".bin", ".bin.bak", ".bin.tmp", ".bin.delete", ".bin.delete.bak", ".bin.delete.tmp" };
        private readonly HashSet<Guid> conflictingProfiles = new HashSet<Guid>();
        private Document defaultOwnerDocument;
        private bool creationRosterComplete;

        private sealed class Source
        {
            internal Guid Owner;
            internal string Path;
        }

        public CompanionOwnerArchive LoadShared()
        {
            creationRosterComplete = false;
            var errors = new List<string>();
            Guid defaultOwner = Guid.Empty;
            // The same-version creation lease spans the full name snapshot and
            // all first commits. A second process may use other healthy files,
            // but must acquire this lease BEFORE an explicit fresh roster read.
            try { defaultOwner = ReadDefaultOwner(); }
            catch (Exception error) when (ArchiveError(error)) { errors.Add("共享名单不能创建新队友：" + error.Message); }

            var sources = new Dictionary<Guid, List<Source>>();
            bool covered = true;
            if (OrdinaryDirectory(CharactersPath))
                foreach (string directory in Directory.GetFileSystemEntries(CharactersPath))
                {
                    if (!TryArchiveId(Path.GetFileName(directory), out var owner)) continue;
                    try { DiscoverOwner(directory, owner, sources, errors); }
                    catch (Exception error) when (ArchiveError(error))
                    {
                        covered = false;
                        errors.Add(owner.ToString("N") + "：" + error.Message);
                    }
                }

            // Discover physical claims before opening a body or scheduling its
            // deletion. Even a corrupt or busy second claim prevents arbitrary
            // selection of the first one; aliases never constitute claims.
            if (covered) conflictingProfiles.Clear();
            foreach (var claim in sources)
                if (claim.Value.Count > 1) conflictingProfiles.Add(claim.Key);

            var profiles = new List<CompanionProfile>();
            var deletions = new List<CompanionDeletion>();
            var unavailable = new HashSet<Guid>(conflictingProfiles);
            ReadSources(sources, profiles, deletions, unavailable, errors);
            creationRosterComplete = errors.Count == 0 && defaultOwner != Guid.Empty && unavailable.Count == 0;
            return new CompanionOwnerArchive(defaultOwner, profiles.AsReadOnly(), errors.Count == 0 ? null : String.Join("；", errors),
                deletions.AsReadOnly(), new List<Guid>(unavailable).AsReadOnly());
        }

        private static void DiscoverOwner(string directory, Guid owner, Dictionary<Guid, List<Source>> sources, List<string> errors)
        {
            if (!OrdinaryDirectory(directory)) throw new IOException("原队友档案目录已不存在。");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFileSystemEntries(directory))
            {
                // A stable lock is not a saved character. It deliberately
                // survives a fully completed deletion and never reserves a name.
                foreach (string suffix in RosterSuffixes)
                {
                    if (!file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                    string name = Path.GetFileName(file);
                    string idText = name.Substring(0, name.Length - suffix.Length);
                    if (!TryArchiveId(idText, out var profile))
                    {
                        errors.Add(Path.GetFileName(file) + "：队友档案的文件名无效。");
                        break;
                    }
                    string path = file.Substring(0, file.Length - suffix.Length + ".bin".Length);
                    if (!paths.Add(path)) break;
                    if (!sources.TryGetValue(profile, out var claims)) sources.Add(profile, claims = new List<Source>());
                    claims.Add(new Source { Owner = owner, Path = path });
                    break;
                }
            }
        }

        private void ReadSources(Dictionary<Guid, List<Source>> sources, List<CompanionProfile> profiles,
            List<CompanionDeletion> deletions, HashSet<Guid> unavailable, List<string> errors)
        {
            foreach (var claim in sources)
            {
                Guid id = claim.Key;
                if (claim.Value.Count != 1 || conflictingProfiles.Contains(id))
                {
                    unavailable.Add(id);
                    errors.Add(id.ToString("N") + "：同一队友身份对应多份档案，已隔离这些档案。");
                    continue;
                }
                var source = claim.Value[0];
                Document freshlyOpened = null;
                try
                {
                    CheckCharacterPaths(source.Path);
                    string marker = source.Path + ".delete";
                    if (HasOrdinaryFile(marker))
                    {
                        // A committed marker, including an invalid one, blocks
                        // the live body. Only a verified exact marker can resume.
                        deletions.Add(ReadDeletion(marker, source.Owner, id).Deletion);
                        continue;
                    }
                    if (!documents.TryGetValue(source.Path, out var document)) document = freshlyOpened = OpenCharacter(source.Path);
                    if (!HasOrdinaryFile(source.Path)) throw new InvalidDataException("原队友档案已不存在，未使用旧副本。");
                    if (freshlyOpened == null) VerifyRetainedPrimary(source.Path, document);
                    var profile = Decode(document.Contents);
                    if (profile.OwnerId != source.Owner || profile.Id != id)
                        throw new InvalidDataException("队友档案身份与目录不符。");
                    profiles.Add(LoadDisplay(document, profile, freshlyOpened != null));
                }
                catch (Exception error) when (ArchiveError(error))
                {
                    // Explicit retry can reopen an unreadable member, not an
                    // already accepted document or a protected failed capture.
                    if (freshlyOpened != null) Release(freshlyOpened);
                    unavailable.Add(id);
                    errors.Add(id.ToString("N") + "：" + error.Message);
                }
            }
        }

        private static void VerifyRetainedPrimary(string path, Document document)
        {
            // The lease excludes other archive writers, not independent file
            // replacement. On roster retry compare the actual primary to the
            // accepted whole-file SHA, without rebasing the document or its lease.
            if (document.Contents == null) throw new IOException("该队友的原档案尚未确认保存，未载入身体。");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
                if (stream.Length != document.Contents.Length ||
                    !String.Equals(Convert.ToBase64String(sha.ComputeHash(stream)), document.Identity, StringComparison.Ordinal))
                    throw new IOException("队友主档案内容已变化，未载入旧档案。");
        }

        private static bool TryArchiveId(string text, out Guid id) => Guid.TryParseExact(text, "N", out id) && text.Length == 32 && id != Guid.Empty;

        private void RequireUnambiguous(Guid id)
        {
            if (conflictingProfiles.Contains(id)) throw new IOException("队友档案身份冲突，未修改任何冲突档案。");
        }

        private Guid ReadDefaultOwner()
        {
            if (defaultOwnerDocument != null) return ConfirmDefaultOwner();
            OrdinaryDirectory(root, create: true);
            string path = Path.Combine(root, DefaultOwnerFile);
            CheckDocumentFiles(path);
            var document = ReadDocument(path, OwnerBytes);
            try
            {
                if (document.Contents == null) Write(document, Guid.NewGuid().ToByteArray());
                Guid owner = DecodeOwner(document.Contents);
                defaultOwnerDocument = document;
                return owner;
            }
            finally { if (defaultOwnerDocument == null) document.Storage.Dispose(); }
        }

        private Guid ConfirmDefaultOwner()
        {
            var document = defaultOwnerDocument;
            if (document == null || !OrdinaryDirectory(root)) throw new IOException("没有可用的共享名单创建租约。");
            CheckDocumentFiles(document.Path);
            using (var stream = new FileStream(document.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                if (!EqualBytes(ReadExact(stream, OwnerBytes), document.Contents))
                    throw new IOException("新队友的默认存储归属已变化，未创建档案。");
            return DecodeOwner(document.Contents);
        }

        public void LinkExistingOwner(string oldCharacterKey, string newCharacterKey)
        {
            string source = OwnerPath(oldCharacterKey), destination = OwnerPath(newCharacterKey);
            if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) return;
            // Native moves can preserve a legacy alias. They never choose the
            // shared roster or allocate an owner for an unmapped real player.
            Guid owner = ReadOwnerMapping(source, create: false);
            if (owner != Guid.Empty) LinkOwner(newCharacterKey, owner);
        }

        private Guid ReadOwnerMapping(string path, bool create)
        {
            if (!OrdinaryDirectory(Path.GetDirectoryName(path), create)) return Guid.Empty;
            CheckDocumentFiles(path);
            if (!create && !HasOrdinaryFile(path) && !HasOrdinaryFile(path + ".bak") && !HasOrdinaryFile(path + ".tmp")) return Guid.Empty;
            var document = ReadDocument(path, OwnerBytes);
            try
            {
                if (document.Contents == null)
                {
                    if (!create) return Guid.Empty;
                    Write(document, Guid.NewGuid().ToByteArray());
                }
                return DecodeOwner(document.Contents);
            }
            finally { document.Storage.Dispose(); }
        }

        private static Guid DecodeOwner(byte[] bytes)
        {
            Guid owner = bytes != null && bytes.Length == OwnerBytes ? new Guid(bytes) : Guid.Empty;
            if (owner == Guid.Empty) throw new InvalidDataException("队友档案的归属记录无效，已保留原件。");
            return owner;
        }

        private string OwnerPath(string characterKey)
        {
            if (String.IsNullOrWhiteSpace(characterKey)) throw new ArgumentException("Character file identity is required.");
            string key;
            using (var sha = SHA256.Create()) key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(characterKey))).Replace("-", "").ToLowerInvariant();
            return Path.Combine(root, "owners", key + ".bin");
        }

        // Concrete compatibility readers for fixtures that still construct the
        // previous on-disk layout. Production only opens the shared roster.
        public CompanionOwnerArchive LoadOwner(string characterKey)
        {
            Guid owner = ReadOwnerMapping(OwnerPath(characterKey), create: true);
            var sources = new Dictionary<Guid, List<Source>>();
            var errors = new List<string>();
            string path = Path.Combine(CharactersPath, owner.ToString("N"));
            if (OrdinaryDirectory(path)) DiscoverOwner(path, owner, sources, errors);
            var profiles = new List<CompanionProfile>();
            var deletions = new List<CompanionDeletion>();
            ReadSources(sources, profiles, deletions, new HashSet<Guid>(), errors);
            profiles.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            return new CompanionOwnerArchive(owner, profiles.AsReadOnly(), errors.Count == 0 ? null : String.Join("；", errors), deletions.AsReadOnly());
        }

        public void LinkOwner(string characterKey, Guid ownerId)
        {
            if (ownerId == Guid.Empty) throw new ArgumentException("Owner is required.");
            string path = OwnerPath(characterKey);
            OrdinaryDirectory(Path.GetDirectoryName(path), create: true);
            CheckDocumentFiles(path);
            var document = ReadDocument(path, OwnerBytes);
            try
            {
                if (document.Contents == null) Write(document, ownerId.ToByteArray());
                else if (DecodeOwner(document.Contents) != ownerId)
                    throw new InvalidDataException("迁移目标已有不同归属，未覆盖人物关联。");
            }
            finally { document.Storage.Dispose(); }
        }
    }
}
