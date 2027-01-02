using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using JueMingR.Platform.Settings;

namespace JueMingR.Features.ChestFavorites
{
    public sealed class FavoriteLayoutCodec
    {
        public const int MaximumBytes = 2 * 1024 * 1024;
        private const int Header = 0x3146434A; // JCF1
        private readonly bool bank;
        private readonly string identity;
        public FavoriteLayoutCodec(string identity, bool bank)
        { this.identity = identity; this.bank = bank; }

        public static bool ReadSwitch(byte[] bytes)
        {
            var root = PreferenceJson.Read(bytes, "JueMingR.ChestFavorites", "format", "version", "enabled");
            string value = PreferenceJson.Required(root, "enabled", "boolean").Value;
            if (value != "true" && value != "false") throw PreferenceJson.Invalid();
            return value == "true";
        }

        public static byte[] WriteSwitch(bool enabled) => Encoding.UTF8.GetBytes(
            "{\"format\":\"JueMingR.ChestFavorites\",\"version\":1,\"enabled\":" + (enabled ? "true" : "false") + "}\n");

        public byte[] Encode(FavoriteLayout value)
        {
            if (value.Bank != bank) throw new InvalidOperationException();
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            using (var hash = SHA256.Create())
            {
                writer.Write(Header);
                writer.Write((byte)(bank ? 1 : 0));
                writer.Write(Encoding.ASCII.GetBytes(identity));
                writer.Write(value.Count);
                foreach (var pair in value.Rows)
                {
                    writer.Write(pair.Key);
                    writer.Write(pair.Value);
                }
                writer.Write(hash.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
                return stream.ToArray();
            }
        }

        public FavoriteLayout Decode(byte[] bytes)
        {
            int end = bytes.Length - 32;
            if (end < 9 + identity.Length || bytes.Length > MaximumBytes) throw PreferenceJson.Invalid();
            using (var hash = SHA256.Create())
            {
                var expected = hash.ComputeHash(bytes, 0, end);
                for (int i = 0; i < expected.Length; i++) if (expected[i] != bytes[end + i]) throw PreferenceJson.Invalid();
            }
            using (var reader = new BinaryReader(new MemoryStream(bytes, 0, end, false)))
            {
                if (reader.ReadInt32() != Header || reader.ReadByte() != (bank ? 1 : 0) ||
                    Encoding.ASCII.GetString(reader.ReadBytes(identity.Length)) != identity) throw PreferenceJson.Invalid();
                int count = reader.ReadInt32(), slots = bank ? FavoriteLayout.BankSlots : FavoriteLayout.WorldSlots;
                if (count < 0 || count > (bank ? 1 : 8000) || end - reader.BaseStream.Position != count * (slots + 4))
                    throw PreferenceJson.Invalid();
                var value = new FavoriteLayout(bank);
                for (int i = 0; i < count; i++)
                {
                    int key = reader.ReadInt32();
                    if (value.HasMarks(key) || (bank ? key != 0 : (uint)(key >> 16) >= 8400 || (key & 65535) >= 2400))
                        throw PreferenceJson.Invalid();
                    var row = reader.ReadBytes(slots);
                    bool marked = false;
                    foreach (byte cell in row)
                    {
                        if (cell > 1 && (!bank || cell < 71 || cell > 74)) throw PreferenceJson.Invalid();
                        marked |= cell != 0;
                    }
                    if (!marked) throw PreferenceJson.Invalid();
                    value.ReadRow(key, row);
                }
                return value;
            }
        }
    }
}
