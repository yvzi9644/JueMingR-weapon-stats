using System;
using System.Collections.Generic;

namespace JueMingR.Features.ChestFavorites
{
    // The file worker and an in-progress transfer may still hold an older
    // snapshot. Copy only the touched bucket and row, never the entire world.
    public sealed class FavoriteLayout
    {
        public const int WorldSlots = 200, BankSlots = 40;
        private const int Buckets = 64;
        private readonly Dictionary<int, byte[]>[] rows;
        public int Count { get; private set; }
        public bool Bank { get; }

        public FavoriteLayout(bool bank)
        {
            Bank = bank;
            rows = new Dictionary<int, byte[]>[Buckets];
        }

        private FavoriteLayout(FavoriteLayout source, int key, byte[] changed)
        {
            Bank = source.Bank;
            rows = (Dictionary<int, byte[]>[])source.rows.Clone();
            int index = Bucket(key);
            var prior = rows[index];
            var next = prior == null ? new Dictionary<int, byte[]>() : new Dictionary<int, byte[]>(prior);
            if (changed == null) next.Remove(key); else next[key] = changed;
            Count = source.Count + next.Count - (prior?.Count ?? 0);
            rows[index] = next;
        }

        public static int Origin(int x, int y) => (x << 16) | y;
        private static int Bucket(int key) => (key ^ (key >> 16)) & (Buckets - 1);
        internal byte[] Find(int key)
        {
            var bucket = rows[Bucket(key)];
            return bucket != null && bucket.TryGetValue(key, out var row) ? row : null;
        }
        internal IEnumerable<KeyValuePair<int, byte[]>> Rows
        {
            get
            {
                foreach (var bucket in rows)
                    if (bucket != null) foreach (var pair in bucket) yield return pair;
            }
        }
        internal void ReadRow(int key, byte[] row)
        {
            int index = Bucket(key);
            var bucket = rows[index] ?? (rows[index] = new Dictionary<int, byte[]>());
            bucket.Add(key, row);
            Count++;
        }

        public bool HasMarks(int key) => Find(key) != null;
        public byte At(int key, int slot)
        {
            var row = Find(key);
            return row == null || (uint)slot >= (uint)row.Length ? (byte)0 : row[slot];
        }

        // Zero is unmarked. One reserves a position without a denomination.
        // Types 71..74 describe only a piggy-bank placement preference.
        public FavoriteLayout With(int key, int slot, bool marked, int type)
        {
            int capacity = Bank ? BankSlots : WorldSlots;
            if ((uint)slot >= capacity || Bank && key != 0) throw new ArgumentOutOfRangeException();
            byte value = !marked ? (byte)0 : Bank && type >= 71 && type <= 74 ? (byte)type : (byte)1;
            var prior = Find(key);
            if ((prior?[slot] ?? 0) == value) return this;
            var next = prior == null ? new byte[capacity] : (byte[])prior.Clone();
            next[slot] = value;
            if (!marked && !Array.Exists(next, cell => cell != 0)) next = null;
            return new FavoriteLayout(this, key, next);
        }

        public FavoriteLayout Remove(int key) => HasMarks(key) ? new FavoriteLayout(this, key, null) : this;
    }
}
