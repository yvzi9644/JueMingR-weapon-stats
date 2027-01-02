using System;
using System.Collections.Generic;

namespace JueMingR.Platform.Instruments
{
    // One sequential worker owns the TXT directory lease and snapshots.
    // Scan acquires the lease on first use and may retry after contention.
    public interface IInstrumentLibraryStorage : IDisposable
    {
        IReadOnlyList<InstrumentStoredFile> Scan(int maximumEntries, int maximumBytes, int maximumTotal, out string warning);
        InstrumentStoredFile Create(string name, byte[] source);
        InstrumentStoredFile Rename(string name, string identity, string newName);
        void DeleteToRecycle(string name, string identity);
        void OpenFolder();
    }

    // Name is a stem, never a path. The worker shares immutable source bytes
    // with its entries. An unreadable item carries no token authorizing edits.
    public sealed class InstrumentStoredFile
    {
        public InstrumentStoredFile(string name, byte[] source, string identity = null, string error = null)
        { Name = name; Source = source; Identity = identity; Error = error; }

        public string Name { get; }
        public byte[] Source { get; }
        public string Identity { get; }
        public string Error { get; }
    }
}
