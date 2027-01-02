using System;
using System.Collections.Generic;
using JueMingR.Platform.Instruments;

namespace JueMingR.Features.Instruments
{
    // Equality is always byte-for-byte, including BOM and line endings. The
    // worker takes ownership of the bounded copy; hash only once per read.
    // A content key can share a parse, never authority over another file.
    internal sealed class InstrumentSource : IEquatable<InstrumentSource>
    {
        internal readonly byte[] Bytes;
        private readonly int hash;

        internal InstrumentSource(byte[] bytes)
        {
            Bytes = bytes;
            int value = 17;
            foreach (byte b in bytes) value = unchecked(value * 31 + b);
            hash = value;
        }

        public override int GetHashCode() => hash;
        public override bool Equals(object other) => Equals(other as InstrumentSource);
        public bool Equals(InstrumentSource other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || other.hash != hash || other.Bytes.Length != Bytes.Length) return false;
            for (int i = 0; i < Bytes.Length; i++) if (Bytes[i] != other.Bytes[i]) return false;
            return true;
        }
    }

    public sealed class InstrumentEntry
    {
        internal readonly InstrumentSource Source;
        internal readonly string Identity;
        internal readonly int RequiredEvents;
        public bool Pending { get; }
        public string Id { get; }
        public string Name { get; }
        public string Status { get; }
        public InstrumentSong Song { get; }
        public bool CanPlay { get; }
        public bool CanEdit => Identity != null;

        // The session ID follows the underlying file across a verified
        // rename. An external replacement—even with identical bytes—gets
        // its own ID so an old edit or playing session cannot follow it.
        internal InstrumentEntry(InstrumentStoredFile file, InstrumentSource source)
            : this(Guid.NewGuid().ToString("N"), file.Name, source == null ? null : file.Identity, source,
                source == null ? file.Error ?? "请刷新曲库后重新读取文件。" : "正在检查乐谱", null, source != null, 0) { }

        private InstrumentEntry(string id, string name, string identity, InstrumentSource source,
            string status, InstrumentSong song, bool pending, int requiredEvents)
        {
            Id = id; Name = name; Identity = identity; Source = source; Status = status; Song = song;
            Pending = pending; RequiredEvents = requiredEvents;
            if (song != null)
                foreach (var version in song.Versions)
                    if (version.Playable) { CanPlay = true; break; }
        }

        internal InstrumentEntry Rename(InstrumentStoredFile file) =>
            file.Name == Name && file.Identity == Identity ? this :
                new InstrumentEntry(Id, file.Name, file.Identity, Source, Status, Song, Pending, RequiredEvents);

        internal InstrumentEntry Queue() => new InstrumentEntry(Id, Name, Identity, Source, "正在检查乐谱", null, true, 0);

        internal InstrumentEntry Complete(InstrumentSong song, string reason, int events = 0) =>
            new InstrumentEntry(Id, Name, Identity, Source, reason, song, false, events);
    }

    public sealed class InstrumentLibrarySnapshot
    {
        public static readonly InstrumentLibrarySnapshot Empty =
            new InstrumentLibrarySnapshot(Array.Empty<InstrumentEntry>(), false, "正在读取曲库。", 0);
        public IReadOnlyList<InstrumentEntry> Entries { get; }
        public bool Writable { get; }
        // Feedback belongs to one completed command. Background parses can
        // publish newer rows without notifying the UI of the same edit twice.
        public string Message { get; }
        public long Completed { get; }
        public int Imported { get; }
        public string RenamedId { get; }

        internal InstrumentLibrarySnapshot(InstrumentEntry[] entries, bool writable, string message, long completed,
            int imported = 0, string renamedId = null)
        {
            Entries = Array.AsReadOnly(entries); Writable = writable; Message = message; Completed = completed;
            Imported = imported; RenamedId = renamedId;
        }

        public InstrumentEntry Find(string id)
        {
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].Id == id) return Entries[i];
            return null;
        }
    }
}
