using System;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using JueMingR.Platform.Settings;

namespace JueMingR.Infrastructure.Storage
{
    public sealed class AtomicFileDocument : IPreferenceStorage
    {
        private readonly int MaximumBytes;
        private readonly bool protectRecovery;
        private readonly bool classifyWriteIo;
        private readonly bool classifyReadIo;
        private bool reportPrimaryBusy;
        private readonly bool requireClearTemporary;
        private const string MissingIdentity = "missing";
        private readonly string path;
        private FileStream writerLease;
        private PreferenceReadResult initialRead;
        private string acceptedIdentity;
        private PreferenceWriteStatus? protection;
        private string protectionError;
        private bool unconfirmed;
        private bool disposed;
        private string retainedSourcePath;
        private readonly string[] additionalRetainedSourcePaths;
        private bool retainSource;
#if DEBUG
        // Instance-local fault seam: exercises the real owned-candidate failure
        // path without affecting another document or any Release installation.
        internal bool DebugCandidateWriteFailure { get; set; }
#endif

        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery = false)
            : this(fullDocumentPath, maximumBytes, protectRecovery, null) { }
        // Opt in only when the caller can translate the extra codes. Preserve
        // the original status, recovery policy and error contract elsewhere.
        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery, bool classifyWriteIo)
            : this(fullDocumentPath, maximumBytes, protectRecovery)
        { this.classifyWriteIo = classifyWriteIo; }
        // Callers handling manual recovery can identify a busy primary on
        // both initial read and reopen. Existing write-only callers cannot.
        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery, bool classifyDocumentIo, bool requireClearTemporary)
            : this(fullDocumentPath, maximumBytes, protectRecovery, classifyDocumentIo)
        { classifyReadIo = classifyDocumentIo; this.requireClearTemporary = requireClearTemporary; }
        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery, string retainedSourceSuffix)
            : this(fullDocumentPath, maximumBytes, protectRecovery, retainedSourceSuffix, null) { }
        // A reopened migration-aware setting must check the temporary file
        // before decoding, while retaining the original source archive policy.
        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery, string retainedSourceSuffix, bool requireClearTemporary)
            : this(fullDocumentPath, maximumBytes, protectRecovery, retainedSourceSuffix)
        { this.requireClearTemporary = requireClearTemporary; }
        public AtomicFileDocument(string fullDocumentPath, int maximumBytes, bool protectRecovery, string retainedSourceSuffix, string[] additionalRetainedSourceSuffixes)
        {
            if (String.IsNullOrWhiteSpace(fullDocumentPath) || !Path.IsPathRooted(fullDocumentPath))
                throw new ArgumentException("An explicit absolute document path is required.", nameof(fullDocumentPath));
            if (maximumBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
            MaximumBytes = maximumBytes; this.protectRecovery = protectRecovery;
            path = Path.GetFullPath(fullDocumentPath);
            if (retainedSourceSuffix != null)
            {
                ValidateRetainedSuffix(retainedSourceSuffix);
                retainedSourcePath = path + retainedSourceSuffix;
            }
            additionalRetainedSourcePaths = new string[additionalRetainedSourceSuffixes?.Length ?? 0];
            for(int n=0;n<additionalRetainedSourcePaths.Length;n++)
            { ValidateRetainedSuffix(additionalRetainedSourceSuffixes[n]); additionalRetainedSourcePaths[n]=path+additionalRetainedSourceSuffixes[n]; }
            // IsPathRooted also accepts C:file and \file on Windows; those silently
            // depend on a working directory/drive and are not host-resolved data roots.
            if (!String.Equals(Path.GetPathRoot(fullDocumentPath), Path.GetPathRoot(path), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("A fully qualified document path is required.", nameof(fullDocumentPath));
        }

        // Archive readers that can reopen and revalidate a baseline may
        // handle an occupied primary like an occupied lease. This opt-in
        // changes no write, backup, migration or temporary-file policy.
        public static AtomicFileDocument ForArchiveRead(string path, int maximumBytes,
            string retainedSourceSuffix = null, string[] additionalRetainedSourceSuffixes = null)
        {
            return new AtomicFileDocument(path, maximumBytes, true, retainedSourceSuffix, additionalRetainedSourceSuffixes)
            { reportPrimaryBusy = true };
        }

        public PreferenceReadResult Read()
        {
            if (disposed) return ReadFailure(PreferenceReadStatus.IoFailure, "storage-disposed");
            if (initialRead != null) return initialRead;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // The stable lock file is never deleted: deleting it after releasing the
                // handle would race another process acquiring the same document lease.
                writerLease = new FileStream(path + ".lock", FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException exception)
            {
                bool busy = IsSharingViolation(exception);
                return RememberFailure(busy ? PreferenceReadStatus.Busy : PreferenceReadStatus.IoFailure,
                    busy ? PreferenceWriteStatus.Busy : PreferenceWriteStatus.IoFailure,
                    busy ? "another-writer" : "data-root-io-failure");
            }
            catch (UnauthorizedAccessException) { return RememberIoFailure("data-root-access-denied"); }
            catch (SecurityException) { return RememberIoFailure("data-root-access-denied"); }

            // An explicit reopen after a precommit failure must not claim
            // recovery if a candidate survived. Ordinary first reads and
            // backup policies are unchanged. Never open or delete the candidate.
            if (requireClearTemporary)
            {
                try { File.GetAttributes(path + ".tmp"); return RememberIoFailure("document-temporary-exists"); }
                catch (FileNotFoundException) { }
                catch (IOException) { return RememberIoFailure("temporary-check-failed"); }
                catch (UnauthorizedAccessException) { return RememberIoFailure("temporary-check-failed"); }
                catch (SecurityException) { return RememberIoFailure("temporary-check-failed"); }
            }
            try
            {
                using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] bytes = ReadBounded(source);
                    if (bytes == null)
                        return RememberFailure(PreferenceReadStatus.TooLarge, PreferenceWriteStatus.IoFailure,
                            "document-too-large");
                    acceptedIdentity = Identity(bytes);
                    initialRead = new PreferenceReadResult(PreferenceReadStatus.Loaded, bytes, acceptedIdentity, null);
                }
            }
            catch (FileNotFoundException)
            {
                if (protectRecovery && (File.Exists(path + ".bak") || File.Exists(path + ".tmp") || Directory.Exists(path + ".bak") || Directory.Exists(path + ".tmp") ||
                    HasRetainedRecovery()))
                    return RememberIoFailure("missing-document-with-recovery-material");
                acceptedIdentity = MissingIdentity;
                initialRead = new PreferenceReadResult(PreferenceReadStatus.Missing, null, acceptedIdentity, null);
            }
            catch (IOException error)
            {
                if (reportPrimaryBusy && IsSharingViolation(error))
                    return RememberFailure(PreferenceReadStatus.Busy, PreferenceWriteStatus.Busy, "document-read-busy");
                return RememberIoFailure(classifyReadIo && IsSharingViolation(error)
                    ? "document-read-busy" : "document-read-io-failure");
            }
            catch (UnauthorizedAccessException) { return RememberIoFailure("document-read-access-denied"); }
            catch (SecurityException) { return RememberIoFailure("document-read-access-denied"); }
            return initialRead;
        }

        // A protected missing document may still own its normal writer lease.
        // Companion deletion needs that exact lease while verifying recovery files.
        internal bool HasWriteLease => !disposed && writerLease != null;

        // Called on the document worker only after the semantic decoder has
        // validated the entire known older format. The adapter never parses JSON.
        public void RetainLoadedSource()
        {
            if (retainedSourcePath == null || initialRead == null || initialRead.Status != PreferenceReadStatus.Loaded)
                throw new InvalidOperationException("retained-source-requires-validated-load");
            retainSource = true;
        }
        // The validated semantic decoder chooses the old version's archive.
        // Mechanical storage still owns all path and exact-byte protection.
        public void RetainLoadedSource(string suffix)
        {
            ValidateRetainedSuffix(suffix);
            if (retainSource && !String.Equals(retainedSourcePath, path + suffix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("retained-source-already-selected");
            retainedSourcePath = path + suffix; RetainLoadedSource();
        }
        private void ValidateRetainedSuffix(string suffix)
        {
            if (!protectRecovery || suffix == null || suffix.Length < 2 || suffix[0] != '.' ||
                suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || String.Equals(suffix, ".bak", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(suffix, ".tmp", StringComparison.OrdinalIgnoreCase) || String.Equals(suffix, ".lock", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("invalid-retained-source-suffix");
        }
        private bool HasRetainedRecovery()
        {
            if(retainedSourcePath!=null && (File.Exists(retainedSourcePath) || Directory.Exists(retainedSourcePath)))return true;
            foreach(string candidate in additionalRetainedSourcePaths)if(File.Exists(candidate) || Directory.Exists(candidate))return true;
            return false;
        }

        // Opt-in for owners that must recognize a backup before rotating it. This
        // is not a recovery read and does not replace the cached primary identity.
        internal PreferenceReadResult ReadBackup()
        {
            if (!HasWriteLease) return ReadFailure(PreferenceReadStatus.IoFailure, "backup-without-writer-lease");
            try
            {
                using (var backup = OpenBackup())
                {
                    if (backup == null) return new PreferenceReadResult(PreferenceReadStatus.Missing, null, MissingIdentity, null);
                    byte[] bytes = ReadBounded(backup);
                    return bytes == null ? ReadFailure(PreferenceReadStatus.TooLarge, "backup-too-large") :
                        new PreferenceReadResult(PreferenceReadStatus.Loaded, bytes, Identity(bytes), null);
                }
            }
            catch (IOException) { return ReadFailure(PreferenceReadStatus.IoFailure, "backup-read-failed"); }
            catch (UnauthorizedAccessException) { return ReadFailure(PreferenceReadStatus.IoFailure, "backup-read-failed"); }
            catch (SecurityException) { return ReadFailure(PreferenceReadStatus.IoFailure, "backup-read-failed"); }
        }

        private FileStream OpenBackup() => OpenOrdinaryRead(path + ".bak");

        private static FileStream OpenOrdinaryRead(string candidate)
        {
            try
            {
                if ((File.GetAttributes(candidate) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                    throw new IOException("Recovery path is not an ordinary file.");
                return new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (FileNotFoundException) { return null; }
        }

        private bool MatchesBackup(string expected)
        {
            if (expected == null) return true;
            // Windows cannot replace an open backup destination. Verify the exact
            // observed bytes under the writer lease, not a CAS against unrelated processes.
            using (var backup = OpenBackup())
                return String.Equals(backup == null ? MissingIdentity : Identity(ReadBounded(backup)), expected, StringComparison.Ordinal);
        }

        // Keep Write unique: existing Harmony fixtures select it by name.
        public PreferenceWriteResult Write(string expectedIdentity, byte[] contents) =>
            WriteCore(expectedIdentity, contents, null, keepBackup: false);

        internal PreferenceWriteResult WriteWithVerifiedBackup(string expectedIdentity, byte[] contents, string expectedBackupIdentity) =>
            WriteCore(expectedIdentity, contents, expectedBackupIdentity, keepBackup: false);

        // Some partial updates must not consume an existing recovery generation.
        // Keep .bak untouched, but still retain the actual displaced primary until both identities are confirmed.
        internal PreferenceWriteResult WriteKeepingBackup(string expectedIdentity, byte[] contents, string expectedBackupIdentity = null) =>
            WriteCore(expectedIdentity, contents, expectedBackupIdentity, keepBackup: true);

        private PreferenceWriteResult WriteCore(string expectedIdentity, byte[] contents, string expectedBackupIdentity, bool keepBackup)
        {
            if (disposed) return Failure(PreferenceWriteStatus.IoFailure, "storage-disposed");
            if (protection.HasValue) return new PreferenceWriteResult(protection.Value, null, protectionError, unconfirmed, true);
            if (initialRead == null || !String.Equals(expectedIdentity, acceptedIdentity, StringComparison.Ordinal) ||
                (keepBackup && acceptedIdentity == MissingIdentity))
                return Protect(PreferenceWriteStatus.Conflict, "unexpected-source-identity");
            if (contents == null || contents.Length > MaximumBytes)
                return Protect(PreferenceWriteStatus.IoFailure, "invalid-candidate-size");

            // This adapter has no JSON knowledge. Only a successful semantic load (or
            // Missing) may reach here; corrupt/future/unknown-field documents stay read-only.
            byte[] candidate = (byte[])contents.Clone();
            string candidateIdentity = Identity(candidate);
            string temporaryPath = path + (keepBackup ? ".replacement.tmp" : ".tmp");
            string displacedPath = path + (keepBackup ? ".tmp" : ".bak");
            bool ownsTemporary = false;
            bool ownsDisplacedSlot = false;
            bool commitAttempted = false;
            try
            {
                // Reserve the usual recovery slot with CreateNew; an interrupted
                // update then blocks future ordinary writes without touching .bak.
                if (keepBackup)
                    using (new FileStream(displacedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        ownsDisplacedSlot = true;
                using (var temporary = new FileStream(temporaryPath, FileMode.CreateNew,
                    FileAccess.ReadWrite, FileShare.None))
                {
                    ownsTemporary = true;
#if DEBUG
                    if (DebugCandidateWriteFailure)
                    {
                        temporary.Write(candidate, 0, Math.Max(1, candidate.Length / 2));
                        temporary.Flush(true);
                        throw new IOException("isolated-owned-candidate-write-failure");
                    }
#endif
                    temporary.Write(candidate, 0, candidate.Length);
                    temporary.Flush(true);
                    temporary.Position = 0;
                    if (!String.Equals(Identity(ReadBounded(temporary)), candidateIdentity, StringComparison.Ordinal))
                        return Protect(PreferenceWriteStatus.IoFailure, "candidate-verification-failed");
                }

                if (acceptedIdentity == MissingIdentity)
                {
                    if (!MatchesBackup(expectedBackupIdentity))
                        return Protect(PreferenceWriteStatus.Conflict, "external-backup-change");
                    // Move is the first-create commit point and never overwrites an existing
                    // destination, including a file appearing after the initial Missing read.
                    commitAttempted = true;
                    try { File.Move(temporaryPath, path); }
                    catch (IOException)
                    {
                        if (File.Exists(path) || Directory.Exists(path))
                            return Protect(PreferenceWriteStatus.Conflict, "first-create-conflict");
                        throw;
                    }
                }
                else
                {
                    using (var source = new FileStream(path, FileMode.Open, FileAccess.Read,
                        FileShare.Read | FileShare.Delete))
                    {
                        byte[] current = ReadBounded(source);
                        if (current == null || !String.Equals(Identity(current), expectedIdentity, StringComparison.Ordinal))
                            return Protect(PreferenceWriteStatus.Conflict, "external-document-change");
                        if (retainSource && !RetainOriginal(current, expectedIdentity))
                            return Protect(PreferenceWriteStatus.Conflict, "retained-source-conflict");

                        if (!MatchesBackup(expectedBackupIdentity) || (keepBackup && !MatchesScratch(displacedPath, null)))
                            return Protect(PreferenceWriteStatus.Conflict, "external-backup-change");

                        // This handle forbids ordinary in-place writers through Replace.
                        // Delete sharing is required for our replacement; it also means an
                        // uncooperative external atomic rename is outside this exclusion.
                        // Replace preserves the actual displaced bytes, then we verify them.
                        commitAttempted = true;
                        File.Replace(temporaryPath, path, displacedPath);
                    }
                    using (var backup = keepBackup ? OpenOrdinaryRead(displacedPath) :
                        new FileStream(displacedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        byte[] previous = backup == null ? null : ReadBounded(backup);
                        if (previous == null || !String.Equals(Identity(previous), expectedIdentity, StringComparison.Ordinal))
                            return Protect(PreferenceWriteStatus.Conflict, "replace-race-backup-preserved", true);
                    }
                }

                using (var committed = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] actual = ReadBounded(committed);
                    if (actual == null || !String.Equals(Identity(actual), candidateIdentity, StringComparison.Ordinal))
                        return Protect(PreferenceWriteStatus.Conflict, "committed-document-changed", true);
                    if (ownsDisplacedSlot) RetireVerifiedScratch(displacedPath, expectedIdentity);
                }
                acceptedIdentity = candidateIdentity;
                retainSource = false;
                return new PreferenceWriteResult(PreferenceWriteStatus.Saved, candidateIdentity, null);
            }
            catch (FileNotFoundException)
            {
                return Protect(PreferenceWriteStatus.Conflict, "document-disappeared", commitAttempted);
            }
            catch (IOException error)
            {
                return WriteIoFailure(commitAttempted, ownsTemporary, classifyWriteIo
                    ? WriteIoReason(error, ownsTemporary) : "document-write-io-failure");
            }
            catch (UnauthorizedAccessException) { return WriteIoFailure(commitAttempted, ownsTemporary, "document-write-access-denied"); }
            catch (SecurityException) { return WriteIoFailure(commitAttempted, ownsTemporary, "document-write-access-denied"); }
            finally
            {
                // Never delete a preexisting temp. After an ambiguous failed OS commit,
                // leave our one bounded candidate for recovery instead of guessing state.
                if (ownsTemporary && !commitAttempted)
                {
                    try { File.Delete(temporaryPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }
                }
                if (ownsDisplacedSlot && !commitAttempted) RetireVerifiedScratch(displacedPath, null);
            }
        }

        private bool MatchesScratch(string scratch, string expected)
        {
            using (var source = OpenOrdinaryRead(scratch))
                return source != null && (expected == null ? source.Length == 0 :
                    String.Equals(Identity(ReadBounded(source)), expected, StringComparison.Ordinal));
        }

        private void RetireVerifiedScratch(string scratch, string expected)
        {
            // A leftover scratch can block later writes, but is not a failed binding commit.
            // With the writer lease still held, retire only the verified original or empty reservation.
            try { if (MatchesScratch(scratch, expected)) File.Delete(scratch); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (writerLease != null) writerLease.Dispose();
        }

        private bool RetainOriginal(byte[] current, string expectedIdentity)
        {
            // This exact archive is never rotated, overwritten or automatically
            // restored. A failed partial archive remains recovery material.
            bool exists;
            try
            {
                FileAttributes attributes = File.GetAttributes(retainedSourcePath);
                // Matching bytes through a link to the primary would cease to be
                // the old format as soon as Replace changes the primary's target.
                // Only an ordinary file at this exact archive path is acceptable.
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0) return false;
                exists = true;
            }
            catch (FileNotFoundException) { exists = false; }
            if (!exists)
            {
                using (var archive = new FileStream(retainedSourcePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    archive.Write(current, 0, current.Length); archive.Flush(true); archive.Position = 0;
                    return String.Equals(Identity(ReadBounded(archive)), expectedIdentity, StringComparison.Ordinal);
                }
            }
            using (var archive = new FileStream(retainedSourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                return String.Equals(Identity(ReadBounded(archive)), expectedIdentity, StringComparison.Ordinal);
        }

        private static string WriteIoReason(IOException error, bool ownsTemporary)
        {
            // Only classify known Windows errors. Never propagate file names
            // or exception messages to the worker receipt.
            if (IsSharingViolation(error)) return "document-write-busy";
            if (error is DirectoryNotFoundException) return "document-directory-missing";
            if (error is PathTooLongException) return "document-path-too-long";
            int code = error.HResult & 0xffff;
            if (code == 39 || code == 112) return "document-disk-full";
            if (!ownsTemporary && (code == 80 || code == 183)) return "document-temporary-exists";
            return "document-write-io-failure";
        }

        private PreferenceWriteResult WriteIoFailure(bool commitAttempted, bool ownsTemporary, string error)
        {
            // Notes can retry a known precommit failure; all ambiguous commits and
            // preexisting recovery material remain latched. Configuration keeps its
            // original terminal-failure behavior. Failed temp cleanup will make the
            // next CreateNew fail safely, never overwrite that surviving candidate.
            return protectRecovery && ownsTemporary && !commitAttempted
                ? Failure(PreferenceWriteStatus.IoFailure, error) : Protect(PreferenceWriteStatus.IoFailure, error, commitAttempted);
        }

        private PreferenceReadResult RememberIoFailure(string error)
        {
            return RememberFailure(PreferenceReadStatus.IoFailure, PreferenceWriteStatus.IoFailure, error);
        }

        private PreferenceReadResult RememberFailure(PreferenceReadStatus readStatus, PreferenceWriteStatus writeStatus, string error)
        {
            protection = writeStatus;
            protectionError = error;
            initialRead = ReadFailure(readStatus, error);
            return initialRead;
        }

        private PreferenceWriteResult Protect(PreferenceWriteStatus status, string error, bool commitUnconfirmed = false)
        {
            // A conflict or ambiguous I/O failure is terminal for this instance. In
            // particular, another save must not rotate away a conflict recovery backup.
            protection = status;
            protectionError = error;
            unconfirmed = commitUnconfirmed;
            return new PreferenceWriteResult(status, null, error, commitUnconfirmed, true);
        }

        private static PreferenceReadResult ReadFailure(PreferenceReadStatus status, string error)
        {
            return new PreferenceReadResult(status, null, null, error);
        }

        private static PreferenceWriteResult Failure(PreferenceWriteStatus status, string error)
        {
            return new PreferenceWriteResult(status, null, error);
        }

        private byte[] ReadBounded(FileStream stream)
        {
            if (stream.Length > MaximumBytes) return null;
            byte[] result = new byte[(int)stream.Length];
            int offset = 0;
            while (offset < result.Length)
            {
                int count = stream.Read(result, offset, result.Length - offset);
                if (count == 0) throw new IOException("Document changed while reading.");
                offset += count;
            }
            if (stream.ReadByte() != -1) throw new IOException("Document grew while reading.");
            return result;
        }

        private static string Identity(byte[] bytes)
        {
            if (bytes == null) return null;
            using (SHA256 hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private static bool IsSharingViolation(IOException exception)
        {
            int code = exception.HResult & 0xffff;
            return code == 32 || code == 33;
        }
    }
}
