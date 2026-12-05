using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Llm;
using JueMingR.Platform.Settings;
using static JueMingR.Infrastructure.Llm.LlmJson;

namespace JueMingR.Infrastructure.Llm
{
    public sealed class LlmFileStore : ILlmStore, ILlmChatArchiveStore, IDisposable
    {
        private const int SettingsBytes = 2 * 1024 * 1024;
        private const int SecretsBytes = 2 * 1024 * 1024;
        private const int HistoryBytes = 2 * 1024 * 1024;
        private const int SecretEntryLimit = 144;
        private const string SettingsFormat = "JueMingR.Llm.Connections";
        private const string SecretsFormat = "JueMingR.Llm.Credentials";
        private const string HistoryFormat = "JueMingR.Llm.PublicHistory";
        private const string BackupUnrecognized = "无法确认凭据备份的来源，原文件已保留。";
        private const string CleanupUnconfirmed = "连接配置已保存，但无法确认旧凭据已清理。";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly PropertyInfo[] PersistedOptions = typeof(LlmConnectionSettings).GetProperties();
        private static readonly Lazy<Dictionary<string, LlmPreset>> RoutingPresets = new Lazy<Dictionary<string, LlmPreset>>(
            () => LlmPresetCatalog.Load().ToDictionary(preset => preset.Id, StringComparer.Ordinal));
        private readonly string directory;
        private readonly string settingsPath;
        private readonly AtomicFileDocument settingsFile;
        private readonly AtomicFileDocument secretsFile;
        private readonly SemaphoreSlim connectionWork = new SemaphoreSlim(1);
        private readonly SemaphoreSlim historyWork = new SemaphoreSlim(1);
        private readonly HashSet<string> protectedHistories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> historyIdentities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> historyBackupIdentities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> unclearedHistoryBackups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string settingsIdentity;
        private string settingsBackupIdentity;
        private string secretsIdentity;
        private string secretsBackupIdentity;
        private bool settingsProtected;
        private bool secretsProtected;
        private Dictionary<Guid, string> encrypted = new Dictionary<Guid, string>();
        private HashSet<Guid> liveReferences = new HashSet<Guid>();
        private HashSet<Guid> settingsBackupReferences = new HashSet<Guid>();
        private HashSet<Guid> backupReferences = new HashSet<Guid>();

        public LlmFileStore(string fullGameDirectory)
        {
            if (string.IsNullOrWhiteSpace(fullGameDirectory) || !Path.IsPathRooted(fullGameDirectory) ||
                !string.Equals(Path.GetPathRoot(fullGameDirectory), Path.GetPathRoot(Path.GetFullPath(fullGameDirectory)),
                    StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("An absolute, host-resolved game directory is required.", nameof(fullGameDirectory));
            directory = Path.Combine(Path.GetFullPath(fullGameDirectory), "JueMingRData", "Llm");
            settingsPath = Path.Combine(directory, "connections.json");
            settingsFile = new AtomicFileDocument(settingsPath, SettingsBytes, true);
            secretsFile = new AtomicFileDocument(Path.Combine(directory, "credentials.json"), SecretsBytes, true);
        }

        public Task<LlmStoredConfiguration> LoadAsync() => RunAsync(connectionWork, Load);

        // A durable character deletion may clean its own legacy data even
        // while model services are paused. A new install has nothing to open.
        public async Task CleanupDeletedProfileWithoutCredentialsAsync(Guid owner, Guid profile)
        {
            try { File.GetAttributes(directory); }
            catch (FileNotFoundException) { return; }
            catch (DirectoryNotFoundException) { return; }
            await ClearHistoryAsync(owner, profile).ConfigureAwait(false);
            await ForgetBindingWithoutCredentialsAsync(owner, profile).ConfigureAwait(false);
        }

        // Edit only the public binding document, leaving credentials unopened.
        public Task ForgetBindingWithoutCredentialsAsync(Guid owner, Guid profile) => RunAsync(connectionWork, () =>
        {
            const string label = "模型连接配置";
            // One short lease per deletion. AtomicFileDocument deliberately
            // caches its initial read for a live configuration editor.
            using (var bindingFile = new AtomicFileDocument(settingsPath, SettingsBytes, true))
            try
            {
                object document = Read(bindingFile, SettingsFormat, label, out string identity, maximumVersion: 2);
                if (document == null) return false;
                var current = new LlmStoredConfiguration();
                DecodeSettings(document, current);
                if (!current.Bindings.ContainsKey(Tuple.Create(owner, profile))) return false;
                var bindings = Records(document, "bindings", 512);
                bool IsOtherBinding(object row)
                {
                    var rowOwner = Id(Text(row, "owner"));
                    var rowProfile = Id(Text(row, "profile"));
                    return rowOwner != owner || rowProfile != profile;
                }
                var remaining = bindings.Where(IsOtherBinding).ToArray();
                RequireMap(document)["bindings"] = remaining;
                // This edition cannot decide whether the preceding settings generation
                // is still needed to recognize an interrupted Full credential cleanup.
                byte[] bytes = Bytes(document, SettingsBytes);
                ConfirmCommit(bindingFile.WriteKeepingBackup(identity, bytes), label);
                return true;
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                throw ForDocument(exception, label);
            }
        });

        private LlmStoredConfiguration Load()
        {
            var result = new LlmStoredConfiguration();
            try
            {
                object document = Read(settingsFile, SettingsFormat, "模型连接配置", out settingsIdentity, maximumVersion: 2);
                if (document != null) DecodeSettings(document, result);
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                settingsProtected = true;
                throw ForDocument(exception, "模型连接配置");
            }

            liveReferences = References(result);
            var scopes = result.Connections.Values.Where(row => row.SecretVersion != Guid.Empty)
                .ToDictionary(row => row.SecretVersion);
            try
            {
                object document = Read(secretsFile, SecretsFormat, "受保护凭据", out secretsIdentity);
                if (document == null && liveReferences.Count != 0)
                    result.SecretStatus = "受保护凭据文件缺失，请重新填写 API Key。";
                if (document != null) encrypted = DecodeCredentials(document);
                foreach (var row in encrypted)
                {
                    if (!scopes.TryGetValue(row.Key, out var scope)) continue;
                    try { result.Secrets.Add(row.Key, Unprotect(scope, row.Value)); }
                    catch (Exception exception) when (IsDocumentError(exception))
                    {
                        result.SecretStatus = "有些连接的受保护凭据无法解密，请重新填写。";
                    }
                }
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                secretsProtected = true;
                result.Secrets.Clear();
                result.SecretStatus = ForDocument(exception, "受保护凭据").Message;
            }
            if (liveReferences.Any(id => !result.Secrets.ContainsKey(id)) && result.SecretStatus == null)
                result.SecretStatus = "有些连接缺少受保护凭据，请重新填写。";
            settingsBackupReferences = ReadSettingsBackupReferences();
            if (settingsBackupIdentity == null && result.SecretStatus == null)
                result.SecretStatus = "无法确认连接配置备份，原文件已保留。";
            if (!secretsProtected)
            {
                RecognizeCredentialsBackup();
                if (secretsBackupIdentity == null && result.SecretStatus == null) result.SecretStatus = BackupUnrecognized;
            }
            return result;
        }

        private HashSet<Guid> ReadSettingsBackupReferences()
        {
            try
            {
                object document = Read(settingsFile.ReadBackup(), SettingsFormat, "模型连接备份", out string identity, maximumVersion: 2);
                var previous = new LlmStoredConfiguration();
                if (document != null) DecodeSettings(document, previous);
                settingsBackupIdentity = identity;
                return References(previous);
            }
            catch (Exception exception) when (IsDocumentError(exception)) { return new HashSet<Guid>(); }
        }

        private void RecognizeCredentialsBackup()
        {
            try
            {
                object document = Read(secretsFile.ReadBackup(), SecretsFormat, "凭据备份", out string identity);
                if (document != null)
                {
                    var backup = DecodeCredentials(document);
                    // An immutable version always has the same ciphertext. For a backup
                    // with no matching current row (e.g. interrupted deletion of the last
                    // key), require a reference from this store's current or previous settings.
                    if (backup.Any(row => encrypted.TryGetValue(row.Key, out string value) && value != row.Value)) return;
                    if (backup.Count != 0 && !backup.Keys.Any(id => encrypted.ContainsKey(id) ||
                        liveReferences.Contains(id) || settingsBackupReferences.Contains(id))) return;
                    backupReferences = new HashSet<Guid>(backup.Keys);
                }
                secretsBackupIdentity = identity;
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                // A valid primary can still be used; an unrecognized backup is never a rotation target.
            }
        }

        public Task SaveAsync(LlmStoredConfiguration configuration) => RunAsync(connectionWork, () =>
        {
            if (settingsProtected || settingsIdentity == null || settingsBackupIdentity == null)
                throw Storage("模型连接配置或备份受保护，未覆盖原文件。");
            HashSet<Guid> next = References(configuration);
            byte[] publicBytes = EncodeSettings(configuration);
            if (next.Any(id => configuration.Secrets.ContainsKey(id) && !encrypted.ContainsKey(id)))
            {
                if (secretsProtected || secretsIdentity == null || secretsBackupIdentity == null)
                    throw Storage("无法安全保存凭据，未更改连接配置。原文件已保留。");
                // Stage new immutable versions without removing old ones. An unsuccessful
                // or interrupted settings commit must still be able to open its old references.
                var staged = new Dictionary<Guid, string>(encrypted);
                foreach (LlmStoredConnection row in configuration.Connections.Values)
                    if (row.SecretVersion != Guid.Empty && !staged.ContainsKey(row.SecretVersion) &&
                        configuration.Secrets.TryGetValue(row.SecretVersion, out var secret))
                        staged.Add(row.SecretVersion, Protect(row, secret));
                WriteCredentials(staged);
            }
            string previousSettings = settingsIdentity;
            bool keepSettingsBackup = previousSettings != "missing" && MustKeepSettingsBackup();
            try
            {
                settingsIdentity = keepSettingsBackup
                    ? ConfirmCommit(settingsFile.WriteKeepingBackup(previousSettings, publicBytes, settingsBackupIdentity), "模型连接配置")
                    : Commit(settingsFile, previousSettings, publicBytes, "模型连接配置", settingsBackupIdentity);
            }
            catch (LlmException) { settingsProtected = true; throw; }
            if (!keepSettingsBackup && previousSettings != "missing")
            {
                settingsBackupIdentity = previousSettings;
                settingsBackupReferences = liveReferences;
            }

            bool retired = liveReferences.Any(id => !next.Contains(id));
            liveReferences = next;
            try
            {
                if (retired || encrypted.Keys.Any(id => !next.Contains(id)) || backupReferences.Any(id => !next.Contains(id)))
                    CleanCredentials(keepSettingsBackup);
            }
            catch (Exception exception) when (IsDocumentError(exception) || exception is IOException || exception is UnauthorizedAccessException)
            {
                // Settings are already published. Throwing would leave the caller using
                // old snapshots instead of reporting the separate local cleanup result.
                configuration.SecretStatus = CleanupUnconfirmed;
                return true;
            }
            if (!secretsProtected)
                configuration.SecretStatus = next.Any(id => !configuration.Secrets.ContainsKey(id))
                    ? "有些连接缺少可用的受保护凭据，请重新填写。" : secretsBackupIdentity == null ? BackupUnrecognized : null;
            else if (keepSettingsBackup && configuration.SecretStatus == null)
                configuration.SecretStatus = CleanupUnconfirmed;
            return true;
        });

        private bool MustKeepSettingsBackup()
        {
            if (settingsBackupIdentity == "missing") return false;
            if (secretsProtected || secretsBackupIdentity == null) return true;
            if (settingsBackupReferences.Count == 0) return false;
            if (secretsFile.ReadBackup().Identity != secretsBackupIdentity)
            {
                secretsProtected = true;
                return true;
            }

            // Only the displaced, already-published settings are guaranteed to
            // become .bak on Replace. Keep the older references when they still
            // establish ownership of a credential backup, including the one a
            // prune of the current encrypted generation would leave on interruption.
            bool NeedsOlderReferences(IEnumerable<Guid> versions) =>
                versions.Any(settingsBackupReferences.Contains) && !versions.Any(liveReferences.Contains);
            return NeedsOlderReferences(backupReferences) || NeedsOlderReferences(encrypted.Keys);
        }

        private void CleanCredentials(bool keptSettingsBackup)
        {
            if (secretsProtected || secretsIdentity == null || secretsBackupIdentity == null)
                throw Storage(BackupUnrecognized);
            bool prune = encrypted.Keys.Any(id => !liveReferences.Contains(id));
            if (!prune && !backupReferences.Any(id => !liveReferences.Contains(id))) return;
            // If the older proof had to stay, don't create another backup that
            // would have no persisted reference after an interrupted prune.
            if (prune && keptSettingsBackup && !encrypted.Keys.Any(id => liveReferences.Contains(id) || settingsBackupReferences.Contains(id)))
                throw Storage(CleanupUnconfirmed);

            // Keep the committed reference set stable through both credential rotations.
            // The read-only handle excludes ordinary in-place edits and renames on Windows.
            using (var settings = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                using (var hash = SHA256.Create())
                    if (settings.Length > SettingsBytes || System.Convert.ToBase64String(hash.ComputeHash(settings)) != settingsIdentity)
                        throw Storage("模型连接配置已变化，保留当前凭据。");
                if (prune)
                    WriteCredentials(encrypted.Where(row => liveReferences.Contains(row.Key)).ToDictionary(row => row.Key, row => row.Value));
                // A successful prune itself rotates the old primary into .bak. Rotate
                // it out with the clean generation, verifying that this is still our backup.
                if (backupReferences.Any(id => !liveReferences.Contains(id))) WriteCredentials(encrypted);
            }
        }

        private void WriteCredentials(Dictionary<Guid, string> next)
        {
            if (next.Count > SecretEntryLimit) throw Storage("受保护凭据超出保存容量，原文件已保留。");
            byte[] bytes = Bytes(Document(SecretsFormat, "entries", next.ToDictionary(row => row.Key.ToString("D"), row => row.Value)), SecretsBytes);
            string previous = secretsIdentity;
            try { secretsIdentity = Commit(secretsFile, previous, bytes, "受保护凭据", secretsBackupIdentity); }
            catch (LlmException) { secretsProtected = true; throw; }
            if (previous != "missing")
            {
                secretsBackupIdentity = previous;
                backupReferences = new HashSet<Guid>(encrypted.Keys);
            }
            encrypted = next;
        }

        private static Dictionary<Guid, string> DecodeCredentials(object document)
        {
            Shape(document, "format", "version", "entries");
            var rows = RequireMap(Get(document, "entries"));
            if (rows.Count > SecretEntryLimit) throw Protocol();
            var decoded = new Dictionary<Guid, string>(rows.Count);
            foreach (var row in rows)
            {
                if (!(row.Value is string ciphertext) || ciphertext.Length > 32768) throw Protocol();
                decoded.Add(Id(row.Key), ciphertext);
            }
            return decoded;
        }

        public async Task<IReadOnlyList<LlmHistoryEntry>> LoadHistoryAsync(Guid owner, Guid profile) =>
            (await LoadChatArchiveAsync(owner, profile).ConfigureAwait(false)).Entries;

        public Task<LlmChatArchive> LoadChatArchiveAsync(Guid owner, Guid profile) =>
            RunAsync(historyWork, () =>
            {
                string path = HistoryPath(owner, profile);
                if (unclearedHistoryBackups.ContainsKey(path)) throw Storage("聊天记录的恢复副本尚未确认清空。");
                using (var file = new AtomicFileDocument(path, HistoryBytes, true))
                {
                    var archive = ReadHistory(file, path, out string identity);
                    AcceptHistoryIdentity(path, identity);
                    ObserveHistoryBackup(file, path);
                    return archive;
                }
            });

        public Task SaveHistoryAsync(Guid owner, Guid profile, IReadOnlyList<LlmHistoryEntry> entries)
        {
            LlmHistoryEntry[] accepted = entries.ToArray();
            return RunAsync(historyWork, () => WriteHistory(owner, profile, accepted, null, false));
        }

        public Task SaveChatArchiveAsync(Guid owner, Guid profile, LlmChatArchive archive) =>
            RunAsync(historyWork, () => WriteHistory(owner, profile, archive.Entries, archive.Usage, false));

        public Task ClearHistoryAsync(Guid owner, Guid profile) =>
            RunAsync(historyWork, () => WriteHistory(owner, profile, System.Array.Empty<LlmHistoryEntry>(), LlmChatUsage.Empty, true));

        private bool WriteHistory(Guid owner, Guid profile, IReadOnlyList<LlmHistoryEntry> entries, LlmChatUsage usage, bool clear)
        {
            string path = HistoryPath(owner, profile);
            if (protectedHistories.Contains(path)) throw Storage("聊天历史受保护，未覆盖原件。");
            bool pendingBackup = unclearedHistoryBackups.TryGetValue(path, out string backupIdentity);
            if (!clear && pendingBackup) throw Storage("聊天记录的恢复副本尚未确认清空。");
            using (var file = new AtomicFileDocument(path, HistoryBytes, true))
            {
                var existing = ReadHistory(file, path, out string identity);
                AcceptHistoryIdentity(path, identity);
                if (clear && identity == "missing") return true;
                byte[] bytes = EncodeHistory(entries, usage ?? existing.Usage);
                if (!pendingBackup)
                {
                    ObserveHistoryBackup(file, path);
                    if (!historyBackupIdentities.TryGetValue(path, out string expectedBackup) || expectedBackup == null)
                        throw Storage("无法确认聊天记录的恢复副本，未覆盖原件。");
                    var primary = file.WriteWithVerifiedBackup(identity, bytes, expectedBackup);
                    if (primary.CommitUnconfirmed || primary.Status == PreferenceWriteStatus.Conflict)
                        protectedHistories.Add(path);
                    historyIdentities[path] = ConfirmCommit(primary, "聊天历史");
                    historyBackupIdentities[path] = identity;
                    if (!clear) return true;
                    // The first verified replacement leaves its exact old
                    // primary as .bak. Only clear can resume this half-commit.
                    backupIdentity = identity;
                    identity = historyIdentities[path];
                    unclearedHistoryBackups.Add(path, backupIdentity);
                }
                var written = file.WriteWithVerifiedBackup(identity, bytes, backupIdentity);
                if (written.CommitUnconfirmed || written.Status == PreferenceWriteStatus.Conflict)
                    protectedHistories.Add(path);
                historyIdentities[path] = ConfirmCommit(written, "聊天历史备份");
                historyBackupIdentities[path] = identity;
                unclearedHistoryBackups.Remove(path);
                return true;
            }
        }

        private void ObserveHistoryBackup(AtomicFileDocument file, string path)
        {
            if (historyBackupIdentities.ContainsKey(path)) return;
            // An unreadable backup has no accepted identity yet. A later
            // operation can retry access, but cannot overwrite it in the meantime.
            var backup = file.ReadBackup();
            if (backup.Status == PreferenceReadStatus.Busy || backup.Status == PreferenceReadStatus.IoFailure) return;
            try
            {
                ReadHistory(file, path, out string identity, backup);
                historyBackupIdentities[path] = identity;
            }
            catch (LlmException) { historyBackupIdentities[path] = null; }
        }

        private void AcceptHistoryIdentity(string path, string identity)
        {
            if (protectedHistories.Contains(path) ||
                (historyIdentities.TryGetValue(path, out string accepted) && identity != accepted))
            {
                protectedHistories.Add(path);
                throw Storage("聊天历史已被其他进程改动，原件已保留，本次未写入。");
            }
            historyIdentities[path] = identity;
        }

        private static byte[] EncodeHistory(IReadOnlyList<LlmHistoryEntry> entries, LlmChatUsage usage)
        {
            // Keep the newest complete visible records within the actual UTF-8 budget, including JSON escapes.
            var envelope = Document(HistoryFormat, "entries", System.Array.Empty<object>());
            envelope["version"] = 2;
            envelope["usage"] = new Dictionary<string, object>
            {
                ["since"] = usage.TrackingStartedAt?.ToString("O", CultureInfo.InvariantCulture),
                ["priorUsageUnknown"] = usage.PriorUsageUnknown,
                ["latest"] = UsageRow(usage.LatestConnection),
                ["connections"] = usage.Connections.Select(UsageRow).ToArray()
            };
            int remaining = HistoryBytes - Bytes(envelope, HistoryBytes).Length - 16;
            var accepted = new List<object>();
            for (int index = entries.Count - 1; index >= 0 && accepted.Count < 500; index--)
            {
                LlmHistoryEntry entry = entries[index];
                var row = new Dictionary<string, object>
                {
                    ["id"] = entry.Id.ToString("D"), ["kind"] = entry.Kind, ["text"] = entry.Text,
                    ["time"] = entry.Time.ToString("O", CultureInfo.InvariantCulture)
                };
                if (entry.Presentation != LlmHistoryPresentation.Direct)
                    row["presentation"] = entry.Presentation.ToString();
                if (entry.ProcessId.HasValue)
                    row["process"] = entry.ProcessId.Value.ToString("D");
                int size = Utf8.GetByteCount(Write(row)) + 1;
                if (size > remaining) break;
                remaining -= size;
                accepted.Add(row);
            }
            accepted.Reverse();
            envelope["entries"] = accepted;
            return Bytes(envelope, HistoryBytes);
        }

        private LlmChatArchive ReadHistory(AtomicFileDocument file, string path, out string identity, PreferenceReadResult backup = null)
        {
            var read = backup ?? file.Read();
            // Contention before opening the document does not discredit the
            // accepted source. A later attempt must still match its identity.
            if (read.Status == PreferenceReadStatus.Busy) throw Storage("聊天记录正被使用，本次未写入。");
            try
            {
                object document = Read(read, HistoryFormat, "聊天历史", out identity, maximumVersion: 2);
                if (document == null) return new LlmChatArchive(System.Array.Empty<LlmHistoryEntry>(), null);
                bool legacy = Number(document, "version") == 1;
                bool tracked = !legacy || Has(document, "usage");
                Shape(document, tracked ? new[] { "format", "version", "entries", "usage" } : new[] { "format", "version", "entries" });
                object[] rows = Records(document, "entries", 500);
                var result = new List<LlmHistoryEntry>(rows.Length);
                bool explainsToolSyntax = false;
                for (int i = 0; i < rows.Length; i++)
                {
                    object item = rows[i];
                    Shape(item, new[] { "id", "kind", "text", "time" }
                        .Concat(new[] { "presentation", "process" }.Where(field => Has(item, field))).ToArray());
                    string kind = Text(item, "kind"), text = Text(item, "text");
                    if (string.IsNullOrEmpty(kind) || kind.Length > 32 || text == null ||
                        !DateTimeOffset.TryParseExact(Text(item, "time"), "O", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out DateTimeOffset time))
                        throw Protocol();
                    Guid id = Id(Text(item, "id"));
                    if (kind == "user") explainsToolSyntax = LlmDsmlText.IsDiscussion(text);
                    if (kind == "assistant")
                    {
                        // Pre-repair history may have visible tool markup. The
                        // same reader feeds both the transcript and summaries.
                        var filter = new LlmDsmlText(explainsToolSyntax);
                        text = filter.Next(text) + filter.Flush();
                        if (filter.Suppressed && string.IsNullOrWhiteSpace(text)) continue;
                    }
                    var presentation = LlmHistoryPresentation.Direct;
                    if (Has(item, "presentation"))
                    {
                        string stored = Text(item, "presentation");
                        if (stored == "Process") presentation = LlmHistoryPresentation.Process;
                        else if (stored == "Result") presentation = LlmHistoryPresentation.Result;
                    }
                    Guid? processId = Guid.TryParseExact(Text(item, "process"), "D", out Guid process) && process != Guid.Empty
                        ? process : (Guid?)null;
                    result.Add(new LlmHistoryEntry(id, kind, text, time, presentation, processId));
                }
                return new LlmChatArchive(result, tracked ? ReadUsage(Get(document, "usage"), legacy, rows.Length != 0) : null);
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                if (backup == null) protectedHistories.Add(path);
                throw ForDocument(exception, backup == null ? "聊天历史" : "聊天历史备份");
            }
        }

        private static object UsageRow(LlmConnectionUsage row)
        {
            if (row == null) return null;
            var count = row.Totals;
            return new Dictionary<string, object>
            {
                ["id"] = row.ConnectionId.ToString("D"), ["connection"] = row.Connection, ["model"] = row.Model,
                ["requests"] = count.Requests, ["unknown"] = count.UnknownRequests,
                ["input"] = count.Input, ["output"] = count.Output, ["total"] = count.Total, ["read"] = count.CacheRead,
                ["write"] = count.CacheWrite, ["reasoning"] = count.Reasoning
            };
        }

        private static LlmChatUsage ReadUsage(object value, bool legacy, bool hasEntries)
        {
            Shape(value, legacy ? new[] { "since", "latest", "connections" } : new[] { "since", "priorUsageUnknown", "latest", "connections" });
            bool priorUsageUnknown = legacy ? hasEntries : (Get(value, "priorUsageUnknown") is bool prior ? prior : throw Protocol());
            object start = Get(value, "since");
            DateTimeOffset? since = null;
            if (start != null)
            {
                if (!(start is string stamp) || !DateTimeOffset.TryParseExact(stamp, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    throw Protocol();
                since = parsed;
            }
            object latest = Get(value, "latest");
            var connections = Records(value, "connections", 512).Select(ReadUsageRow).ToArray();
            if (!since.HasValue && (legacy || latest != null || connections.Length != 0)) throw Protocol();
            if (connections.Select(row => (row.ConnectionId, row.Model)).Distinct().Count() != connections.Length) throw Protocol();
            return new LlmChatUsage(since, latest == null ? null : ReadUsageRow(latest), connections, priorUsageUnknown);
        }

        private static LlmConnectionUsage ReadUsageRow(object row)
        {
            Shape(row, "id", "connection", "model", "requests", "unknown", "input", "output", "total", "read", "write", "reasoning");
            string connection = Text(row, "connection"), model = Text(row, "model");
            if (connection == null || connection.Length > 240 || model == null || model.Length > 240) throw Protocol();
            long requests = UsageCounter(row, "requests") ?? throw Protocol();
            long unknown = UsageCounter(row, "unknown") ?? throw Protocol();
            if (unknown > requests) throw Protocol();
            return new LlmConnectionUsage(Id(Text(row, "id"), emptyAllowed: true), connection, model,
                new LlmUsageTotals(requests, unknown, UsageCounter(row, "input"), UsageCounter(row, "output"),
                    UsageCounter(row, "total"), UsageCounter(row, "read"), UsageCounter(row, "write"), UsageCounter(row, "reasoning")));
        }

        private static long? UsageCounter(object row, string name)
        {
            object raw = Get(row, name);
            if (raw == null) return null;
            if (raw is int integer && integer >= 0) return integer;
            if (raw is long longer && longer >= 0) return longer;
            throw Protocol();
        }

        private string HistoryPath(Guid owner, Guid profile)
        {
            if (owner == Guid.Empty || profile == Guid.Empty) throw Storage("聊天归属尚未确定。");
            return Path.Combine(directory, "history", owner.ToString("N"), profile.ToString("N") + ".json");
        }

        private static byte[] EncodeSettings(LlmStoredConfiguration configuration)
        {
            var root = Document(SettingsFormat, "connections", configuration.Connections.Values.Select(row => new Dictionary<string, object>
            {
                ["id"] = row.Id.ToString("D"), ["settings"] = row.Settings, ["secretRef"] = row.SecretVersion.ToString("D"),
                ["modelInfo"] = row.ModelInfo == null ? null : new Dictionary<string, object>
                {
                    ["id"] = row.ModelInfo.Id, ["capability"] = row.ModelInfo.Capability,
                    ["contextWindow"] = row.ModelInfo.ContextWindowTokens, ["maximumOutput"] = row.ModelInfo.MaximumOutputTokens
                },
                ["probes"] = row.Probes.ToDictionary(probe => probe.Key, probe => new Dictionary<string, object>
                {
                    ["success"] = probe.Value.Success, ["time"] = probe.Value.Time.ToString("O", CultureInfo.InvariantCulture)
                })
            }).ToArray());
            root["version"] = 2;
            root["enabled"] = configuration.Enabled;
            root["defaultConnection"] = configuration.DefaultId?.ToString("D");
            root["bindings"] = configuration.Bindings.Select(row => new Dictionary<string, object>
            {
                ["owner"] = row.Key.Item1.ToString("D"), ["profile"] = row.Key.Item2.ToString("D"), ["connection"] = row.Value.ToString("D")
            }).ToArray();
            byte[] bytes = Bytes(root, SettingsBytes);
            DecodeSettings(Parse(Utf8.GetString(bytes)), new LlmStoredConfiguration());
            return bytes;
        }

        private static void DecodeSettings(object document, LlmStoredConfiguration result)
        {
            Shape(document, "format", "version", "connections", "enabled", "defaultConnection", "bindings");
            bool legacy = Number(document, "version") == 1;
            if (!(Get(document, "enabled") is bool enabled)) throw Protocol();
            result.Enabled = enabled;
            object selected = Get(document, "defaultConnection");
            result.DefaultId = selected == null ? (Guid?)null : Id(selected as string, true);
            var secretReferences = new HashSet<Guid>();
            foreach (object row in Records(document, "connections", 48))
            {
                Shape(row, legacy ? new[] { "id", "settings", "secretRef", "probes" } :
                    new[] { "id", "settings", "secretRef", "probes", "modelInfo" });
                Guid id = Id(Text(row, "id")), reference = Id(Text(row, "secretRef"), true);
                if (reference != Guid.Empty && !secretReferences.Add(reference)) throw Protocol();
                object settings = Get(row, "settings");
                Shape(settings, PersistedOptions.Select(option => option.Name).ToArray());
                foreach (PropertyInfo option in PersistedOptions)
                {
                    object value = Get(settings, option.Name);
                    Type nullable = Nullable.GetUnderlyingType(option.PropertyType);
                    Type scalar = nullable ?? option.PropertyType;
                    bool valid = value == null ? nullable != null || scalar == typeof(string) :
                        scalar.IsInstanceOfType(value) || scalar == typeof(double) &&
                        (value is int || value is decimal || value is long);
                    if (!valid) throw Protocol();
                }
                var probes = new Dictionary<string, LlmProbeRecord>(StringComparer.Ordinal);
                foreach (var probe in RequireMap(Get(row, "probes")))
                {
                    Shape(probe.Value, "success", "time");
                    if (probe.Key != "chat" && probe.Key != "tools" && probe.Key != "models" ||
                        !(Get(probe.Value, "success") is bool success) ||
                        !DateTimeOffset.TryParseExact(Text(probe.Value, "time"), "O", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out DateTimeOffset time)) throw Protocol();
                    probes.Add(probe.Key, new LlmProbeRecord(success, time));
                }
                var options = Convert<LlmConnectionSettings>(settings);
                // The old file recorded values, with no explicit/default
                // bit. Migrate only the intact old triple. If any value was
                // changed, preserve the user's entire limit configuration.
                if (legacy && options.InputBudget == 12000 && options.MaxModelTurns == 4 && options.MaxToolCalls == 8)
                {
                    options.InputBudget = 0;
                    options.MaxModelTurns = 0;
                    options.MaxToolCalls = -1;
                }
                var metadata = Get(row, "modelInfo");
                LlmModelInfo modelInfo = null;
                if (metadata != null)
                {
                    Shape(metadata, "id", "capability", "contextWindow", "maximumOutput");
                    string model = Text(metadata, "id"), capability = Text(metadata, "capability");
                    if (model != options.Model || capability == null || capability.Length > 80) throw Protocol();
                    modelInfo = new LlmModelInfo(model, capability, ReadPositiveInt(metadata, "contextWindow"),
                        ReadPositiveInt(metadata, "maximumOutput"));
                }
                result.Connections.Add(id, new LlmStoredConnection(id, options, reference, probes, modelInfo));
            }
            foreach (object row in Records(document, "bindings", 512))
            {
                Shape(row, "owner", "profile", "connection");
                result.Bindings.Add(Tuple.Create(Id(Text(row, "owner")), Id(Text(row, "profile"))), Id(Text(row, "connection"), true));
            }
        }

        private static int? ReadPositiveInt(object value, string field)
        {
            object raw = Get(value, field);
            if (raw == null) return null;
            if (raw is int number && number > 0) return number;
            throw Protocol();
        }

        private static HashSet<Guid> References(LlmStoredConfiguration configuration) =>
            new HashSet<Guid>(configuration.Connections.Values.Select(row => row.SecretVersion).Where(id => id != Guid.Empty));

        private static string Protect(LlmStoredConnection connection, LlmConnectionSecrets secret)
        {
            byte[] clear = null;
            try
            {
                clear = Utf8.GetBytes(Write(new Dictionary<string, string>
                {
                    ["key"] = secret.ApiKey, ["headers"] = secret.Headers, ["proxy"] = secret.ProxyCredentials
                }));
                return System.Convert.ToBase64String(ProtectedData.Protect(clear, Entropy(connection), DataProtectionScope.CurrentUser));
            }
            catch (Exception exception) when (IsDocumentError(exception))
            {
                throw Storage("Windows 无法保护当前凭据，未保存本次连接设置。");
            }
            finally { if (clear != null) System.Array.Clear(clear, 0, clear.Length); }
        }

        private static LlmConnectionSecrets Unprotect(LlmStoredConnection connection, string ciphertext)
        {
            byte[] clear = ProtectedData.Unprotect(System.Convert.FromBase64String(ciphertext), Entropy(connection), DataProtectionScope.CurrentUser);
            try
            {
                object decoded = Parse(Utf8.GetString(clear));
                Shape(decoded, "key", "headers", "proxy");
                if (!(Get(decoded, "key") is string key) || !(Get(decoded, "headers") is string headers) ||
                    !(Get(decoded, "proxy") is string proxy))
                    throw Protocol();
                return new LlmConnectionSecrets(key, headers, proxy);
            }
            finally { System.Array.Clear(clear, 0, clear.Length); }
        }

        private static byte[] Entropy(LlmStoredConnection connection)
        {
            var scope = new LlmConnectionDraft(connection.Id);
            connection.Settings.CopyTo(scope);
            RoutingPresets.Value.TryGetValue(scope.PresetId ?? "", out LlmPreset preset);
            scope.RoutingPreset = preset;
            // A manually edited configuration or moved reference cannot decrypt at a different authority or plan.
            return Utf8.GetBytes(SecretsFormat + "/" + connection.Id.ToString("D") + "/" +
                connection.SecretVersion.ToString("D") + "/" + scope.CredentialScope());
        }

        private static Dictionary<string, object> Document(string format, string section, object value) =>
            new Dictionary<string, object> { ["format"] = format, ["version"] = 1, [section] = value };

        private static object Read(AtomicFileDocument file, string format, string label, out string identity, int maximumVersion = 1) =>
            Read(file.Read(), format, label, out identity, maximumVersion);

        private static object Read(PreferenceReadResult read, string format, string label, out string identity, int maximumVersion = 1)
        {
            identity = read.Identity;
            switch (read.Status)
            {
                case PreferenceReadStatus.Missing: return null;
                case PreferenceReadStatus.Loaded:
                    object document = Parse(Utf8.GetString(read.Contents));
                    if (Text(document, "format") != format) throw Protocol();
                    int version = Number(document, "version");
                    if (version > maximumVersion) throw Storage(label + "由较新版本写入，原件已保留。");
                    if (version < 1) throw Protocol();
                    return document;
                case PreferenceReadStatus.Busy:
                    throw Storage(label + "已被另一个进程打开。");
                case PreferenceReadStatus.TooLarge:
                    throw Storage(label + "超过大小上限，原件已保留。");
                default:
                    throw Storage(label + "无法读取，请检查权限或保留的恢复文件。");
            }
        }

        private static string Commit(AtomicFileDocument file, string identity, byte[] bytes, string label, string backupIdentity = null) =>
            ConfirmCommit(backupIdentity == null ? file.Write(identity, bytes) : file.WriteWithVerifiedBackup(identity, bytes, backupIdentity), label);

        private static string ConfirmCommit(PreferenceWriteResult written, string label)
        {
            if (written.Status == PreferenceWriteStatus.Saved) return written.Identity;
            if (written.CommitUnconfirmed) throw Storage(label + "的保存结果未确认，已暂停写入并保留恢复文件。");
            if (written.Status == PreferenceWriteStatus.Conflict || written.Status == PreferenceWriteStatus.Busy)
                throw Storage(label + "发生写入冲突，已暂停写入。");
            throw Storage(label + "未能保存，请检查磁盘空间和目录权限。");
        }

        private static byte[] Bytes(object document, int maximum)
        {
            try
            {
                byte[] bytes = Utf8.GetBytes(Write(document));
                if (bytes.Length > maximum) throw Storage("配置或聊天历史超出保存容量。");
                return bytes;
            }
            catch (Exception exception) when (LlmHttpOptions.IsJsonError(exception))
            {
                throw Storage("配置或聊天历史超出保存容量或格式无效。");
            }
        }

        private static void Shape(object value, params string[] names)
        {
            Dictionary<string, object> map = RequireMap(value);
            if (map.Count != names.Length || names.Any(name => !map.ContainsKey(name))) throw Protocol();
        }

        private static object[] Records(object document, string name, int limit)
        {
            object section = Get(document, name);
            if (!(section is IList list) || list.Count > limit) throw Protocol();
            return Array(section);
        }

        private static Guid Id(string text, bool emptyAllowed = false)
        {
            if (!Guid.TryParseExact(text, "D", out Guid id) || (!emptyAllowed && id == Guid.Empty)) throw Protocol();
            return id;
        }

        private static bool IsDocumentError(Exception exception) =>
            exception is LlmException || exception is CryptographicException || exception is NotSupportedException ||
            exception is System.Security.SecurityException || LlmHttpOptions.IsJsonError(exception);
        private static LlmException ForDocument(Exception exception, string name) =>
            exception is LlmException safe && safe.Failure == LlmFailure.Storage ? safe :
                Storage(name + "的内容无效或含未知字段，原件已保留。");
        private static LlmException Storage(string message) => new LlmException(LlmFailure.Storage, message);

        private static async Task<T> RunAsync<T>(SemaphoreSlim queue, Func<T> work)
        {
            await queue.WaitAsync().ConfigureAwait(false);
            try { return await Task.Run(work).ConfigureAwait(false); }
            finally { queue.Release(); }
        }

        public void Dispose()
        {
            // The Host retires network and submissions before process shutdown. Locks stay with any
            // accepted background operation until it naturally finishes or the process exits.
            if (!connectionWork.Wait(0)) return;
            try { settingsFile.Dispose(); secretsFile.Dispose(); }
            finally { connectionWork.Release(); }
        }
    }
}
