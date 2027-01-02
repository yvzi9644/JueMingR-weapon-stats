using System;
using System.Collections.Generic;
using System.IO;
using JueMingR.Platform.Settings;

namespace JueMingR.Platform.Blueprint
{
    // One runtime-owned worker owns this port. Only opaque bounded bytes and
    // fixed logical IDs cross it; schema and the meaning of a save stay outside.
    public interface IBlueprintLibraryFiles : IDisposable
    {
        void Open();
        IEnumerable<Guid> EnumerateAssets();
        PreferenceReadResult OpenMetadata(Guid assetId, bool ownedUnpublishedContent = false);
        PreferenceWriteResult WriteMetadata(string expectedIdentity, byte[] contents);
        void CloseMetadata();
        void BeginStage(Guid id);
        void CloseStageWriter();
        void WriteStageBlock(Guid id, long number, byte[] contents, byte[] hash);
        byte[] ReadBlock(Guid id, bool stage, long number);
        Stream OpenIndex(Guid id, bool stage);
        void SealStage(Guid id, byte[] root);
        byte[] ReadRoot(Guid id, bool stage);
        void ValidateLayout(Guid id, bool stage, long blockCount);
        void PromoteStage(Guid stageId, Guid assetId);
        void PrepareCleanup(Guid assetId, BlueprintCleanupProof proof);
        bool CleanupStep(Guid id, bool stage, long blockCount, int budget, BlueprintCleanupProof proof = null);
        // A single in-flight cleanup owns its pinned proof/index and cursor.
        // Closing releases them; a later attempt must validate from disk again.
        void CloseCleanup();
    }
    // Optional single-file library. Enumeration on the base port reads only
    // the index. Explicit refresh is the sole directory discovery request.
    public interface IBlueprintLibraryCatalog
    {
        bool RefreshNeeded { get; }
        IEnumerable<string> Names { get; }
        int IsolatedCount { get; }
        string RefreshNotice { get; }
        bool NameTaken(string name, Guid exceptId);
        bool HasIdentity(Guid id);
        IEnumerable<Guid> FindByContent(string contentHash);
        // Metadata receives (UUID, filename stem, root, legacy metadata).
        // A null stem asks Features to choose a safe legacy migration name.
        // Validation reads an isolated, temporary ID through the base port
        // so concurrent projection work cannot observe an unaccepted file.
        IEnumerable<int> RefreshSteps(Func<Guid, string, byte[], byte[], byte[]> metadata,
            Func<Guid, byte[], IEnumerable<bool>> validate);
    }

    // These identities come from the reliable tombstone, not from files found
    // during cleanup. Stage proofs are authenticated by their mechanical owner.
    public sealed class BlueprintCleanupProof
    {
        public BlueprintCleanupProof(string metadataIdentity, string sourceMetadataIdentity, string rootIdentity, string indexIdentity)
        { MetadataIdentity = metadataIdentity; SourceMetadataIdentity = sourceMetadataIdentity; RootIdentity = rootIdentity; IndexIdentity = indexIdentity; }
        public string MetadataIdentity { get; }
        public string SourceMetadataIdentity { get; }
        public string RootIdentity { get; }
        public string IndexIdentity { get; }
    }
}
