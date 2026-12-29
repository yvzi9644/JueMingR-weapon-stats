using System;
using System.IO;
using System.Threading;
using JueMingR.Features.Landmarks;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Map
{
    internal sealed partial class TerrainScan
    {
        internal const int MaximumBytes = 64 * 1024 * 1024;

        // Only called from the menu's pre-launch prefix. No file handle
        // survives this method or crosses into the asynchronous decoder.
        internal static byte[] CopyBeforeLaunch(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan))
            {
                long size = file.Length;
                if (size <= 0 || size > MaximumBytes) throw new InvalidDataException();
                byte[] bytes = new byte[(int)size];
                for (int read = 0; read < bytes.Length;)
                {
                    int count = file.Read(bytes, read, bytes.Length - read);
                    if (count == 0) throw new EndOfStreamException();
                    read += count;
                }
                return bytes;
            }
        }

        internal static void ValidateSnapshot(byte[] data, Guid worldId, int width, int height)
        {
            using (var input = new BinaryReader(new MemoryStream(data, false)))
                ReadHeader(input, data.Length, worldId, width, height, out _, out _);
        }

        // Only the modern vanilla .wld layout through 1.4.6.2 is understood.
        // Bound all untrusted lengths, including the world and seed strings,
        // before reading the GUID, tile dimensions or column runs.
        private static byte[] ReadHeader(BinaryReader input, int length, Guid id, int width, int height,
            out int first, out int end)
        {
            int version = input.ReadInt32();
            if (version < 269 || version > 329 || input.ReadUInt64() != 0x026369676f6c6572UL ||
                id == Guid.Empty || width <= 0 || height <= 0 || width > 8400 || height > 2400)
                throw new InvalidDataException();
            input.BaseStream.Position = 24;
            int sections = input.ReadInt16();
            if (sections < 3 || sections > 32) throw new InvalidDataException();
            int header = input.ReadInt32();
            first = input.ReadInt32();
            end = input.ReadInt32();
            if (first <= header || end <= first || end >= length) throw new InvalidDataException();
            input.BaseStream.Position += (sections - 3) * 4;
            int types = input.ReadUInt16();
            if (types < 1 || types > 4096) throw new InvalidDataException();
            byte[] frames = input.ReadBytes((types + 7) / 8);
            if (input.BaseStream.Position != header) throw new InvalidDataException();
            SkipText(input);
            SkipText(input);
            input.BaseStream.Position += 8;
            if (new Guid(input.ReadBytes(16)) != id) throw new InvalidDataException();
            input.BaseStream.Position += 20;
            if (input.ReadInt32() != height || input.ReadInt32() != width || input.BaseStream.Position > first)
                throw new InvalidDataException();
            return frames;
        }

        private static void SkipText(BinaryReader input)
        {
            int length = input.ReadByte();
            if (length >= 128) length = (length & 127) | (input.ReadByte() << 7);
            if (length > 1024) throw new InvalidDataException();
            input.BaseStream.Position += length;
        }

        internal static LandmarkBox[] Decode(byte[] data, Guid id, int width, int height, CancellationToken token)
        {
            using (var reader = new BinaryReader(new MemoryStream(data, false)))
            {
                byte[] framed = ReadHeader(reader, data.Length, id, width, height, out int first, out int end);
                reader.BaseStream.Position = first;
                var recognition = new TerrainRecognition(height);
                for (int x = 0; x < width; x++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int y = 0; y < height;)
                    {
                        var value = ReadRun(reader, framed, out int count);
                        if (count <= 0 || count > height - y) throw new InvalidDataException();
                        int stop = y + count;
                        if (value != TerrainEvidence.None)
                            for (; y < stop; y++) recognition.Observe(x, y, value);
                        y = stop;
                    }
                }
                if (reader.BaseStream.Position != end) throw new InvalidDataException();
                return recognition.Finish();
            }
        }

        // Column RLE from WorldFile.LoadWorldTiles. The third flag byte
        // distinguishes shimmer from water and supplies extended wall data.
        private static TerrainEvidence ReadRun(BinaryReader input, byte[] framed, out int count)
        {
            int header = input.ReadByte();
            int second = (header & 1) == 0 ? 0 : input.ReadByte();
            int third = (second & 1) == 0 ? 0 : input.ReadByte();
            if ((third & 1) != 0) input.ReadByte();
            int type = -1, frameX = -1, frameY = -1, liquid = -1;
            if ((header & 2) != 0)
            {
                type = (header & 32) == 0 ? input.ReadByte() : input.ReadUInt16();
                if (type / 8 >= framed.Length) throw new InvalidDataException();
                if ((framed[type / 8] & (1 << (type % 8))) != 0)
                {
                    frameX = input.ReadInt16();
                    frameY = input.ReadInt16();
                }
                if ((third & 8) != 0) input.ReadByte();
            }
            if ((header & 4) != 0)
            {
                input.ReadByte();
                if ((third & 16) != 0) input.ReadByte();
            }
            if ((header & 24) != 0 && input.ReadByte() != 0)
                liquid = (third & 128) != 0 ? LiquidID.Shimmer : ((header >> 3) & 3) - 1;
            if ((third & 64) != 0) input.ReadByte();
            count = 1 + (header < 64 ? 0 : header < 128 ? input.ReadByte() : input.ReadInt16());
            return Classify(type, frameX, frameY, liquid);
        }
    }
}
