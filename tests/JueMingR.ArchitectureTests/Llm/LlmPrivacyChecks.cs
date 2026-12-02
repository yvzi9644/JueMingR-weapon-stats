using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Llm;

namespace JueMingR.ArchitectureTests
{
    internal static partial class LlmConnectionChecks
    {
        private const string ReplacementKey = "fixture-key-rotated";
        private const string OtherKey = "fixture-key-other-connection";

        private static async Task ResponsesRetentionPolicy()
        {
            (string Preset, string BaseUrl, bool StoreOff, bool EncryptedReasoning, bool Reject)[] cases =
            {
                ("openai_official_responses", "https://api.openai.com/v1", true, true, false),
                ("openrouter_official_responses", "https://openrouter.ai/api/v1", true, false, false),
                ("openrouter_official_responses", "https://openrouter.ai/api/v1", true, false, true),
                ("openrouter_official_responses", "https://openrouter.ai/relay/v1", false, false, false),
                ("openai_official_responses", "https://relay.example/v1", false, false, false),
                ("custom_openai_responses", "https://relay.example/v1", false, false, false),
                ("custom_openai_responses", "https://api.openai.com/v1", false, false, false),
                ("bailian_cn_beijing_token_responses", "https://token-plan.cn-beijing.maas.aliyuncs.com/compatible-mode/v1", false, false, false)
            };
            foreach (var test in cases)
            {
                int calls = 0;
                using (var transport = new LlmHttpTransport(_ => new Fixture(request =>
                {
                    calls++;
                    Require(request.RequestUri.AbsoluteUri == test.BaseUrl + "/responses", "actual Responses route");
                    string body = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    Require(test.StoreOff ? body.Contains("\"store\":false") : !body.Contains("\"store\":"), "known route only requests no storage");
                    Require(body.Contains("reasoning.encrypted_content") == test.EncryptedReasoning &&
                        !body.Contains("previous_response_id"), "preserve official reasoning replay without server history");
                    if (!test.Reject) return Sample("openai_responses", false, false);
                    var rejected = Json("{\"error\":{\"code\":\"unknown_parameter\",\"param\":\"store\"}}");
                    rejected.StatusCode = HttpStatusCode.BadRequest;
                    return rejected;
                })))
                {
                    var owner = new LlmConnections(Presets, null, transport);
                    var draft = NewDraft(owner, test.Preset, false);
                    draft.BaseUrl = test.BaseUrl;
                    draft.ApiKey = TestKey;
                    if (test.Reject) await Failure(() => owner.TestChatAsync(draft, CancellationToken.None), LlmFailure.Configuration).ConfigureAwait(false);
                    else Require((await owner.TestChatAsync(draft, CancellationToken.None).ConfigureAwait(false)).Success, "fixture Responses reply");
                    Require(calls == 1, "no fallback or second inference request");
                }
            }
        }

        private static Task RetiredCredentials() => InPrivacyStore(async root =>
        {
            string settings = ModelFile(root, "connections.json"), credentials = ModelFile(root, "credentials.json");
            Guid firstId, secondId, otherRef, replacementRef;
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                var first = NewDraft(owner, "openai_official_responses", false);
                var second = NewDraft(owner, "deepseek_official_chat", false);
                second.ApiKey = OtherKey;
                await owner.SaveAsync(first).ConfigureAwait(false);
                await owner.SaveAsync(second).ConfigureAwait(false);
                firstId = first.Id;
                secondId = second.Id;
                var replacement = owner.Edit(firstId);
                Guid originalRef = replacement.SecretVersion;
                otherRef = owner.Edit(secondId).SecretVersion;
                replacement.ApiKey = ReplacementKey;
                var previousSettings = File.ReadAllBytes(settings);
                await owner.SaveAsync(replacement).ConfigureAwait(false);
                replacementRef = owner.Edit(firstId).SecretVersion;
                Require(replacementRef != originalRef && otherRef != originalRef, "stable references version on actual key change");
                Require(File.ReadAllBytes(settings + ".bak").SequenceEqual(previousSettings), "public configuration keeps its exact prior generation");
                ExpectCredentialGenerations(credentials, replacementRef, otherRef);
            }
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(owner.RevealApiKey(owner.Edit(firstId)) == ReplacementKey && owner.RevealApiKey(owner.Edit(secondId)) == OtherKey,
                    "CurrentUser DPAPI reload decrypts replacement and unrelated key");
                await owner.DeleteAsync(firstId).ConfigureAwait(false);
                Require(owner.List().Single().Id == secondId && owner.Edit(secondId).SecretVersion == otherRef &&
                    owner.RevealApiKey(owner.Edit(secondId)) == OtherKey, "deletion leaves the unrelated connection live");
                ExpectCredentialGenerations(credentials, otherRef);
            }
            using (var store = new LlmFileStore(root))
            {
                var saved = await store.LoadAsync().ConfigureAwait(false);
                Require(saved.Connections.Count == 1 && saved.Secrets[otherRef].ApiKey == OtherKey, "unrelated key survives a second reload");
            }
        });

        private static Task CredentialCommitFailureAndResume() => InPrivacyStore(async root =>
        {
            string settings = ModelFile(root, "connections.json"), credentials = ModelFile(root, "credentials.json");
            const string UnknownCandidate = "fixture config recovery file";
            Guid id, originalRef, newRef;
            Guid profileOwner = Guid.NewGuid(), targetProfile = Guid.NewGuid(), otherProfile = Guid.NewGuid();
            byte[] originalCredentials;
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                var first = NewDraft(owner, "openai_official_responses", false);
                await owner.SaveAsync(first).ConfigureAwait(false);
                id = first.Id;
                var edit = owner.Edit(id);
                originalRef = edit.SecretVersion;
                byte[] originalSettings = File.ReadAllBytes(settings);
                originalCredentials = File.ReadAllBytes(credentials);
                File.WriteAllText(settings + ".tmp", UnknownCandidate);
                edit.ApiKey = ReplacementKey;
                await Failure(() => owner.SaveAsync(edit), LlmFailure.Storage).ConfigureAwait(false);
                Require(File.ReadAllBytes(settings).SequenceEqual(originalSettings) && File.ReadAllText(settings + ".tmp") == UnknownCandidate &&
                    owner.Edit(id).SecretVersion == originalRef && owner.RevealApiKey(owner.Edit(id)) == TestKey,
                    "failed configuration commit keeps the old live credential and recovery original");
                Require(CredentialRefs(credentials).Count == 2 && CredentialRefs(credentials).Contains(originalRef) &&
                    File.ReadAllBytes(credentials + ".bak").SequenceEqual(originalCredentials), "only staging ran before the failed commit");
            }
            // Explicitly resolve the conflict in the isolated fixture. A load never erases staged credentials.
            File.Delete(settings + ".tmp");
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(CredentialRefs(credentials).Count == 2 && owner.RevealApiKey(owner.Edit(id)) == TestKey,
                    "restart remains read-only and uses the last committed reference");
                await owner.SetEnabledAsync(true).ConfigureAwait(false);
                ExpectCredentialGenerations(credentials, originalRef);
                await owner.SetBindingAsync(profileOwner, targetProfile, id).ConfigureAwait(false);
                await owner.SetBindingAsync(profileOwner, otherProfile, Guid.Empty).ConfigureAwait(false);
                await owner.DeleteAsync(id).ConfigureAwait(false);
                Require(owner.GetBinding(profileOwner, targetProfile) == id, "deleted connection still has an explicit binding to forget");
                ExpectCredentialGenerations(credentials);
            }
            // Recreate the crash window after pruning the last key but before rotating its backup.
            // Only the preceding settings generation still names this real DPAPI fixture ciphertext.
            File.WriteAllBytes(credentials + ".bak", originalCredentials);
            byte[] precedingSettings = File.ReadAllBytes(settings + ".bak");
            Require(File.ReadAllText(settings + ".bak").Contains(originalRef.ToString("D")) &&
                !File.ReadAllText(settings).Contains(originalRef.ToString("D")), "only the backup establishes retired credential ownership");
            await ForgetOfflineWithLockedCredentials(root, profileOwner, targetProfile).ConfigureAwait(false);
            Require(File.ReadAllBytes(settings + ".bak").SequenceEqual(precedingSettings) &&
                File.ReadAllBytes(credentials + ".bak").SequenceEqual(originalCredentials) && CredentialRefs(credentials).Count == 0,
                "Special removes only the binding without using up Full recovery evidence");
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(owner.List().Count == 0 && owner.GetBinding(profileOwner, targetProfile) == null &&
                    owner.GetBinding(profileOwner, otherProfile) == Guid.Empty && File.ReadAllBytes(credentials + ".bak").SequenceEqual(originalCredentials),
                    "Full sees exactly the offline unbind and leaves the recognized backup until a save");
                var fresh = NewDraft(owner, "openai_official_responses", false);
                fresh.ApiKey = ReplacementKey;
                await owner.SaveAsync(fresh).ConfigureAwait(false);
                newRef = owner.Edit(fresh.Id).SecretVersion;
                Require(String.IsNullOrEmpty(owner.StorageStatus) && owner.RevealApiKey(owner.Edit(fresh.Id)) == ReplacementKey &&
                    newRef != originalRef && CredentialRefs(credentials).SetEquals(new[] { newRef }) && CredentialRefs(credentials + ".bak").Count == 0,
                    "Full can save a new key and retire the interrupted old backup after offline unbind");
                await owner.SetEnabledAsync(false).ConfigureAwait(false);
            }
            string unknownBackup = File.ReadAllText(settings + ".bak").Replace("\"version\":2", "\"version\":9");
            File.WriteAllText(settings + ".bak", unknownBackup);
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                await Failure(() => owner.SetEnabledAsync(true), LlmFailure.Storage).ConfigureAwait(false);
                Require(!owner.Enabled && File.ReadAllText(settings + ".bak") == unknownBackup, "unknown settings backup is not rotated away");
                Require(CredentialRefs(credentials).SetEquals(new[] { newRef }) && CredentialRefs(credentials + ".bak").Count == 0,
                    "protected Full settings do not modify credential generations");
            }
        });

        private static Task FullSettingsPreserveInterruptedCredentialEvidence() => InPrivacyStore(async root =>
        {
            string settings = ModelFile(root, "connections.json"), credentials = ModelFile(root, "credentials.json");
            Guid retiredRef;
            byte[] retiredCredentials;
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                var original = NewDraft(owner, "openai_official_responses", false);
                await owner.SaveAsync(original).ConfigureAwait(false);
                retiredRef = owner.Edit(original.Id).SecretVersion;
                retiredCredentials = File.ReadAllBytes(credentials);
                await owner.DeleteAsync(original.Id).ConfigureAwait(false);
                ExpectCredentialGenerations(credentials);
            }

            // Exact on-disk generations after an interrupted second rotation:
            // primary is clean, .bak is the old encrypted document, .tmp is the flushed clean candidate.
            byte[] clean = File.ReadAllBytes(credentials), evidence = File.ReadAllBytes(settings + ".bak");
            File.WriteAllBytes(credentials + ".bak", retiredCredentials);
            File.WriteAllBytes(credentials + ".tmp", clean);
            Require(File.ReadAllText(settings + ".bak").Contains(retiredRef.ToString("D")) &&
                !File.ReadAllText(settings).Contains(retiredRef.ToString("D")), "the only public ownership evidence is the preceding settings backup");
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(!owner.Enabled && String.IsNullOrEmpty(owner.StorageStatus), "interrupted backup has recognizable ownership");
                await owner.SetEnabledAsync(true).ConfigureAwait(false);
                Require(owner.Enabled && owner.StorageStatus.Contains("已保存") && owner.StorageStatus.Contains("无法确认"),
                    "ordinary Full settings take effect without pretending the blocked cleanup finished");
                Require(File.ReadAllBytes(settings + ".bak").SequenceEqual(evidence) &&
                    File.ReadAllBytes(credentials).SequenceEqual(clean) && File.ReadAllBytes(credentials + ".bak").SequenceEqual(retiredCredentials) &&
                    File.ReadAllBytes(credentials + ".tmp").SequenceEqual(clean), "the settings save preserves every credential generation and the only proof");
            }

            // An external recovery step clears the protected slot with the leases released.
            // It moves only this fixture's verified candidate aside and does not touch either original.
            File.Move(credentials + ".tmp", credentials + ".fixture-recovered");
            byte[] publishedSettings = File.ReadAllBytes(settings);
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(owner.Enabled && String.IsNullOrEmpty(owner.StorageStatus), "reopened Full sees the saved setting and can still verify the old backup");
                var fresh = NewDraft(owner, "openai_official_responses", false);
                fresh.ApiKey = ReplacementKey;
                await owner.SaveAsync(fresh).ConfigureAwait(false);
                Guid newRef = owner.Edit(fresh.Id).SecretVersion;
                Require(newRef != retiredRef && owner.RevealApiKey(owner.Edit(fresh.Id)) == ReplacementKey &&
                    CredentialRefs(credentials).SetEquals(new[] { newRef }) && CredentialRefs(credentials + ".bak").Count == 0 &&
                    !File.Exists(credentials + ".tmp") && File.ReadAllBytes(settings + ".bak").SequenceEqual(publishedSettings),
                    "new credentials can save and ordinary settings backup rotation resumes once the proof is no longer needed");
            }
        });

        private static async Task OfflineUnbindPreservesPublicBackups()
        {
            foreach (bool future in new[] { true, false })
                await InPrivacyStore(root => CheckOfflineUnbindBackup(root, future)).ConfigureAwait(false);
        }

        private static async Task CheckOfflineUnbindBackup(string root, bool future)
        {
            string settings = ModelFile(root, "connections.json"), credentials = ModelFile(root, "credentials.json");
            Guid profileOwner = Guid.NewGuid(), target = Guid.NewGuid(), other = Guid.NewGuid();
            Guid id, reference;
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                var draft = NewDraft(owner, "openai_official_responses", false);
                await owner.SaveAsync(draft).ConfigureAwait(false);
                id = draft.Id;
                reference = owner.Edit(id).SecretVersion;
                await owner.SetBindingAsync(profileOwner, target, id).ConfigureAwait(false);
                await owner.SetBindingAsync(profileOwner, other, Guid.Empty).ConfigureAwait(false);
                Require(owner.GetBinding(profileOwner, target) == id, "fixture starts with a real binding");
            }
            string previous = File.ReadAllText(settings + ".bak");
            string foreign = future ? previous.Replace("\"version\":2", "\"version\":9") :
                previous.Replace(id.ToString("D"), Guid.NewGuid().ToString("D"))
                    .Replace(reference.ToString("D"), Guid.NewGuid().ToString("D"));
            Require(foreign != previous, "fixture backup differs from the owned generation");
            File.WriteAllText(settings + ".bak", foreign);
            byte[] backup = File.ReadAllBytes(settings + ".bak"), credentialBytes = File.ReadAllBytes(credentials);
            File.Copy(credentials, credentials + ".bak");
            if (future)
            {
                byte[] before = File.ReadAllBytes(settings);
                const string unrelatedCandidate = "fixture protected recovery file";
                File.WriteAllText(settings + ".tmp", unrelatedCandidate);
                await Failure(() => ForgetOfflineWithLockedCredentials(root, profileOwner, target), LlmFailure.Storage).ConfigureAwait(false);
                Require(File.ReadAllBytes(settings).SequenceEqual(before) && File.ReadAllBytes(settings + ".bak").SequenceEqual(backup) &&
                    File.ReadAllText(settings + ".tmp") == unrelatedCandidate, "Special leaves pre-existing recovery material and publishes nothing on failure");
                File.Delete(settings + ".tmp");
            }
            await ForgetOfflineWithLockedCredentials(root, profileOwner, target).ConfigureAwait(false);
            Require(File.ReadAllBytes(settings + ".bak").SequenceEqual(backup) && !File.Exists(settings + ".tmp"),
                "Special preserves a future or same-version unrelated public backup byte-for-byte");
            Require(File.ReadAllBytes(credentials).SequenceEqual(credentialBytes) && File.ReadAllBytes(credentials + ".bak").SequenceEqual(credentialBytes),
                "Special leaves both credential generations untouched");
            using (var store = new LlmFileStore(root))
            {
                var saved = await store.LoadAsync().ConfigureAwait(false);
                Require(!saved.Bindings.ContainsKey(Tuple.Create(profileOwner, target)) &&
                    saved.Bindings[Tuple.Create(profileOwner, other)] == Guid.Empty && saved.Connections[id].SecretVersion == reference,
                    "the bound profile is actually unbound while unrelated binding and connection stay intact");
            }
        }

        private static async Task ForgetOfflineWithLockedCredentials(string root, Guid owner, Guid profile)
        {
            string credentials = ModelFile(root, "credentials.json");
            using (var lease = File.Open(credentials + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var primary = File.Open(credentials, FileMode.Open, FileAccess.Read, FileShare.None))
            using (var backup = File.Open(credentials + ".bak", FileMode.Open, FileAccess.Read, FileShare.None))
            using (var special = new LlmFileStore(root))
                await special.ForgetBindingWithoutCredentialsAsync(owner, profile).ConfigureAwait(false);
        }

        private static async Task CredentialCleanupConflicts()
        {
            foreach (string conflict in new[] { "lock", "changed-after-load", "unknown-version", "unrelated-same-version" })
                await InPrivacyStore(root => CheckCredentialCleanupConflict(root, conflict)).ConfigureAwait(false);
        }

        private static async Task CheckCredentialCleanupConflict(string root, string conflict)
        {
            string credentials = ModelFile(root, "credentials.json"), backup = credentials + ".bak";
            Guid firstId, secondId, firstRef, secondRef;
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                var first = NewDraft(owner, "openai_official_responses", false);
                var second = NewDraft(owner, "deepseek_official_chat", false);
                second.ApiKey = OtherKey;
                await owner.SaveAsync(first).ConfigureAwait(false);
                await owner.SaveAsync(second).ConfigureAwait(false);
                firstId = first.Id;
                secondId = second.Id;
                firstRef = owner.Edit(firstId).SecretVersion;
                secondRef = owner.Edit(secondId).SecretVersion;
            }
            if (conflict == "unknown-version") File.WriteAllText(backup, File.ReadAllText(backup).Replace("\"version\":1", "\"version\":9"));
            if (conflict == "unrelated-same-version") File.WriteAllText(backup, File.ReadAllText(backup).Replace(firstRef.ToString("D"), Guid.NewGuid().ToString("D")));
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                if (conflict == "changed-after-load") File.AppendAllText(backup, " \r\n");
                byte[] original = File.ReadAllBytes(backup), primary = File.ReadAllBytes(credentials);
                using (var locked = conflict == "lock" ? File.Open(backup, FileMode.Open, FileAccess.Read, FileShare.None) : null)
                    await owner.DeleteAsync(firstId).ConfigureAwait(false);
                Require(owner.List().Single().Id == secondId && owner.RevealApiKey(owner.Edit(secondId)) == OtherKey &&
                    owner.StorageStatus.Contains("已保存") && owner.StorageStatus.Contains("无法确认"),
                    conflict + " is reported as saved configuration with unconfirmed credential cleanup");
                Require(File.ReadAllBytes(backup).SequenceEqual(original) && File.ReadAllBytes(credentials).SequenceEqual(primary),
                    conflict + " leaves both originals unchanged and no live credential lost");
            }
            using (var transport = OfflineModelTransport())
            using (var store = new LlmFileStore(root))
            {
                var owner = new LlmConnections(Presets, store, transport);
                await owner.InitializeAsync().ConfigureAwait(false);
                Require(owner.List().Single().Id == secondId && owner.RevealApiKey(owner.Edit(secondId)) == OtherKey,
                    conflict + " leaves the confirmed configuration reloadable");
                if (conflict == "lock")
                {
                    await owner.SetEnabledAsync(true).ConfigureAwait(false);
                    ExpectCredentialGenerations(credentials, secondRef);
                }
            }
        }

        private static string ModelFile(string root, string name) => Path.Combine(root, "JueMingRData", "Llm", name);

        private static LlmHttpTransport OfflineModelTransport() => new LlmHttpTransport(_ =>
            new Fixture(request => throw new InvalidOperationException("Credential fixture must not send any requests.")));

        private static async Task InPrivacyStore(Func<string, Task> test)
        {
            string root = Path.Combine(Path.GetTempPath(), "JueMingR-Llm-Privacy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try { await test(root).ConfigureAwait(false); }
            finally { Directory.Delete(root, true); }
        }

        private static HashSet<Guid> CredentialRefs(string path) => new HashSet<Guid>(Regex.Matches(File.ReadAllText(path), "\"([a-fA-F0-9-]{36})\"\\s*:")
            .Cast<Match>().Select(match => Guid.ParseExact(match.Groups[1].Value, "D")));

        private static void ExpectCredentialGenerations(string path, params Guid[] active)
        {
            foreach (string generation in new[] { path, path + ".bak" })
            {
                Require(CredentialRefs(generation).SetEquals(active), "both credential generations contain only the expected live references");
                string contents = File.ReadAllText(generation);
                Require(contents.Contains("\"version\":1") && !contents.Contains(TestKey) && !contents.Contains(ReplacementKey) &&
                    !contents.Contains(OtherKey), "unchanged credential schema and no plaintext in either generation");
            }
            Require(!File.Exists(path + ".tmp"), "a successful rotation leaves no temporary credential generation");
        }
    }
}
