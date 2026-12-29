using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionZoneMap
    {
        private const int Magic = 0x5A524D4A; // JMRZ, little endian
        private const int Version = 1;
        internal const int MaximumBytes = MaxRuns * 7 + 128;

        internal byte[] Encode(Guid world)
        {
            using (var stream = new MemoryStream(128 + RunCount * 7))
            using (var writer = new BinaryWriter(stream))
            using (var sha = SHA256.Create())
            {
                writer.Write(Magic); writer.Write(Version); writer.Write(world.ToByteArray());
                writer.Write(Width); writer.Write(Height);
                writer.Write(ForbidBuild); writer.Write((byte)Visible);
                writer.Write(build.PackedValue); writer.Write(interact.PackedValue); writer.Write(move.PackedValue);
                writer.Write(RunCount);
                for (int y = 0; y < Height; y++)
                    if (rows[y] != null)
                        foreach (var r in rows[y])
                        {
                            writer.Write((ushort)y); writer.Write((ushort)r.Left); writer.Write((ushort)r.Right);
                            writer.Write((byte)r.Kind);
                        }
                writer.Flush();
                writer.Write(sha.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
                return stream.ToArray();
            }
        }

        // Reject damage even if the damaged flag happens to be valid. Do not
        // reinterpret foreign worlds, future formats or clipped areas as empty.
        internal static CompanionZoneMap Decode(byte[] bytes, Guid world, int width, int height)
        {
            if (bytes.Length < 82 || bytes.Length > MaximumBytes) throw new InvalidDataException();
            int length = bytes.Length - 32;
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes, 0, length);
                for (int i = 0; i < digest.Length; i++)
                    if (digest[i] != bytes[length + i]) throw new InvalidDataException();
            }
            using (var stream = new MemoryStream(bytes, 0, length, false))
            using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadInt32() != Magic || reader.ReadInt32() != Version ||
                    new Guid(reader.ReadBytes(16)) != world || reader.ReadInt32() != width || reader.ReadInt32() != height)
                    throw new InvalidDataException();
                byte forbid = reader.ReadByte();
                var visible = (ZoneKind)reader.ReadByte();
                var build = new Color { PackedValue = reader.ReadUInt32() };
                var interact = new Color { PackedValue = reader.ReadUInt32() };
                var move = new Color { PackedValue = reader.ReadUInt32() };
                int count = reader.ReadInt32();
                if (forbid > 1 || (visible & ~ZoneKind.All) != 0 || count < 0 || count > MaxRuns ||
                    length - stream.Position != count * 7) throw new InvalidDataException();
                var rows = new Run[height][];
                var row = new List<Run>();
                int lastY = -1;
                for (int i = 0; i < count; i++)
                {
                    int y = reader.ReadUInt16(), left = reader.ReadUInt16(), right = reader.ReadUInt16();
                    var kind = (ZoneKind)reader.ReadByte();
                    if (y < lastY || y >= height || left > right || right >= width ||
                        kind == ZoneKind.None || (kind & ~ZoneKind.All) != 0) throw new InvalidDataException();
                    if (y != lastY)
                    {
                        if (lastY >= 0) rows[lastY] = row.ToArray();
                        row.Clear();
                        lastY = y;
                    }
                    else
                    {
                        var last = row[row.Count - 1];
                        if (last.Right >= left || (last.Right == left - 1 && last.Kind == kind))
                            throw new InvalidDataException();
                    }
                    row.Add(new Run(left, right, kind));
                }
                if (lastY >= 0) rows[lastY] = row.ToArray();
                return new CompanionZoneMap(width, rows, count, forbid != 0, visible, build, interact, move);
            }
        }
    }
}
