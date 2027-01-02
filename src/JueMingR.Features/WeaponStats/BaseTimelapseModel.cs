using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    public enum TimelapseSkyMode
    {
        Daylight = 0,
        LiveTime = 1,
        StarryNight = 2
    }

    public static class TimelapsePresets
    {
        public static readonly int[] SizeWidths = { 240, 360, 480, 600, 800, 1000 };
        public static readonly int[] SizeHeights = { 140, 200, 260, 320, 420, 500 };
        public static readonly string[] SizeLabels =
        {
            "240×140",
            "360×200",
            "480×260",
            "600×320",
            "800×420",
            "1000×500"
        };

        public static readonly int[] IntervalSeconds = { 30, 60, 180, 300, 600 };
        public static readonly string[] IntervalLabels = { "30秒", "1分", "3分", "5分", "10分" };

        public static readonly int[] FpsValues = { 2, 4, 8, 12, 24 };

        public static readonly int[] DiffThresholds = { 0, 8, 25, 80 };
        public static readonly string[] DiffLabels = { "总是拍", "≥8格", "≥25格", "≥80格" };

        public static readonly string[] SkyLabels = { "晴昼", "实时", "星空" };

        public const int MaxCamerasPerWorld = 8;
        public const int MinWidthTiles = 120;
        public const int MaxWidthTiles = 1000;
        public const int MinHeightTiles = 80;
        public const int MaxHeightTiles = 500;
    }

    [DataContract]
    public sealed class TimelapseCameraConfig
    {
        [DataMember(Order = 0)]
        public string Id { get; set; }

        [DataMember(Order = 1)]
        public string Name { get; set; }

        [DataMember(Order = 2)]
        public int CenterTileX { get; set; }

        [DataMember(Order = 3)]
        public int CenterTileY { get; set; }

        [DataMember(Order = 4)]
        public int WidthTiles { get; set; }

        [DataMember(Order = 5)]
        public int HeightTiles { get; set; }

        [DataMember(Order = 6)]
        public bool AutoRecord { get; set; }

        [DataMember(Order = 7)]
        public int IntervalSeconds { get; set; }

        [DataMember(Order = 8)]
        public int MinChangedTiles { get; set; }

        [DataMember(Order = 9)]
        public int SkyMode { get; set; }

        [DataMember(Order = 10)]
        public bool ShowNpcs { get; set; }

        [DataMember(Order = 11)]
        public bool ShowPlayer { get; set; }

        public static TimelapseCameraConfig CreateDefault(string id, string name, int centerX, int centerY)
        {
            return new TimelapseCameraConfig
            {
                Id = id,
                Name = name,
                CenterTileX = centerX,
                CenterTileY = centerY,
                WidthTiles = 480,
                HeightTiles = 260,
                AutoRecord = true,
                IntervalSeconds = 180,
                MinChangedTiles = 8,
                SkyMode = (int)TimelapseSkyMode.Daylight,
                ShowNpcs = true,
                ShowPlayer = false
            };
        }

        public void Clamp()
        {
            if (string.IsNullOrEmpty(Id)) Id = "cam_01";
            if (string.IsNullOrEmpty(Name)) Name = "主机位";
            if (WidthTiles < TimelapsePresets.MinWidthTiles) WidthTiles = TimelapsePresets.MinWidthTiles;
            if (WidthTiles > TimelapsePresets.MaxWidthTiles) WidthTiles = TimelapsePresets.MaxWidthTiles;
            if (HeightTiles < TimelapsePresets.MinHeightTiles) HeightTiles = TimelapsePresets.MinHeightTiles;
            if (HeightTiles > TimelapsePresets.MaxHeightTiles) HeightTiles = TimelapsePresets.MaxHeightTiles;
            if (IntervalSeconds < 10) IntervalSeconds = 10;
            if (IntervalSeconds > 3600) IntervalSeconds = 3600;
            if (MinChangedTiles < 0) MinChangedTiles = 0;
            if (MinChangedTiles > 10000) MinChangedTiles = 10000;
            if (SkyMode < 0 || SkyMode > 2) SkyMode = 0;
        }
    }

    [DataContract]
    public sealed class TimelapseFrameMeta
    {
        [DataMember(Order = 0)]
        public string FileName { get; set; }

        [DataMember(Order = 1)]
        public long CapturedUtcTicks { get; set; }

        [DataMember(Order = 2)]
        public int Width { get; set; }

        [DataMember(Order = 3)]
        public int Height { get; set; }

        [DataMember(Order = 4)]
        public int ChangedTiles { get; set; }

        [DataMember(Order = 5)]
        public bool IsDay { get; set; }

        [DataMember(Order = 6)]
        public string GameTimeText { get; set; }

        [DataMember(Order = 7)]
        public string Note { get; set; }
    }

    [DataContract]
    public sealed class TimelapseWorldManifest
    {
        [DataMember(Order = 0)]
        public int Version { get; set; }

        [DataMember(Order = 1)]
        public string WorldKey { get; set; }

        [DataMember(Order = 2)]
        public string WorldName { get; set; }

        [DataMember(Order = 3)]
        public string SelectedCameraId { get; set; }

        [DataMember(Order = 4)]
        public bool ShowWorldFrameBox { get; set; }

        [DataMember(Order = 5)]
        public bool HighlightDiff { get; set; }

        [DataMember(Order = 6)]
        public int PlaybackFps { get; set; }

        [DataMember(Order = 7)]
        public int GifScale { get; set; }

        [DataMember(Order = 8)]
        public List<TimelapseCameraConfig> Cameras { get; set; }

        public static TimelapseWorldManifest CreateDefault(string worldKey, string worldName)
        {
            return new TimelapseWorldManifest
            {
                Version = 1,
                WorldKey = worldKey,
                WorldName = worldName ?? string.Empty,
                SelectedCameraId = string.Empty,
                ShowWorldFrameBox = true,
                HighlightDiff = true,
                PlaybackFps = 8,
                GifScale = 2,
                Cameras = new List<TimelapseCameraConfig>()
            };
        }

        public void Clamp()
        {
            Version = 1;
            if (WorldKey == null) WorldKey = string.Empty;
            if (WorldName == null) WorldName = string.Empty;
            if (SelectedCameraId == null) SelectedCameraId = string.Empty;
            if (PlaybackFps < 1) PlaybackFps = 1;
            if (PlaybackFps > 30) PlaybackFps = 30;
            if (GifScale != 1 && GifScale != 2) GifScale = 2;
            if (Cameras == null) Cameras = new List<TimelapseCameraConfig>();
            for (int i = 0; i < Cameras.Count; i++)
            {
                if (Cameras[i] == null)
                {
                    Cameras.RemoveAt(i);
                    i--;
                    continue;
                }
                Cameras[i].Clamp();
            }
        }
    }

    public static class TimelapseJsonCodec
    {
        public static string SanitizeWorldKey(int worldId, string worldName)
        {
            var sb = new StringBuilder();
            sb.Append('w');
            sb.Append(worldId);
            sb.Append('_');
            if (!string.IsNullOrEmpty(worldName))
            {
                char[] invalid = Path.GetInvalidFileNameChars();
                int kept = 0;
                for (int i = 0; i < worldName.Length && kept < 28; i++)
                {
                    char ch = worldName[i];
                    if (ch == ' ' || ch == '\t' || ch == '.' || ch == '/' || ch == '\\')
                    {
                        if (sb[sb.Length - 1] != '_') sb.Append('_');
                        continue;
                    }
                    bool bad = false;
                    for (int j = 0; j < invalid.Length; j++)
                    {
                        if (invalid[j] == ch) { bad = true; break; }
                    }
                    if (!bad && ch >= 32)
                    {
                        sb.Append(ch);
                        kept++;
                    }
                }
            }
            string result = sb.ToString().TrimEnd('_', '.');
            return result.Length > 0 ? result : "w0_world";
        }

        public static void WriteManifest(string path, TimelapseWorldManifest manifest)
        {
            WriteJson(path, manifest);
        }

        public static TimelapseWorldManifest ReadManifest(string path, string worldKey, string worldName)
        {
            var loaded = ReadJson<TimelapseWorldManifest>(path);
            if (loaded == null) loaded = TimelapseWorldManifest.CreateDefault(worldKey, worldName);
            loaded.WorldKey = worldKey;
            loaded.WorldName = worldName ?? loaded.WorldName ?? string.Empty;
            loaded.Clamp();
            return loaded;
        }

        public static void WriteFrames(string path, List<TimelapseFrameMeta> frames)
        {
            WriteJson(path, frames ?? new List<TimelapseFrameMeta>());
        }

        public static List<TimelapseFrameMeta> ReadFrames(string path)
        {
            var list = ReadJson<List<TimelapseFrameMeta>>(path);
            return list ?? new List<TimelapseFrameMeta>();
        }

        private static void WriteJson<T>(string path, T value)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string tmp = path + ".tmp";
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                serializer.WriteObject(fs, value);
            }
            AtomicReplace(tmp, path);
        }

        private static T ReadJson<T>(string path) where T : class
        {
            try
            {
                if (!File.Exists(path)) return null;
                var serializer = new DataContractJsonSerializer(typeof(T));
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    return serializer.ReadObject(fs) as T;
                }
            }
            catch
            {
                return null;
            }
        }

        internal static void AtomicReplace(string tmpPath, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }
            File.Move(tmpPath, targetPath);
        }
    }

    // Zero-dependency 8-bit RGBA PNG reader/writer (Filter Type 0 / None)
    // using BCL DeflateStream + standard CRC-32 and Adler-32.
    public static class TimelapsePngCodec
    {
        private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    if ((c & 1) != 0) c = 0xEDB88320u ^ (c >> 1);
                    else c = c >> 1;
                }
                table[n] = c;
            }
            return table;
        }

        private static uint ComputeCrc(byte[] typeBytes, int typeOffset, byte[] data, int dataLength)
        {
            uint c = 0xFFFFFFFFu;
            for (int i = 0; i < 4; i++)
            {
                c = CrcTable[(c ^ typeBytes[typeOffset + i]) & 0xFF] ^ (c >> 8);
            }
            for (int i = 0; i < dataLength; i++)
            {
                c = CrcTable[(c ^ data[i]) & 0xFF] ^ (c >> 8);
            }
            return c ^ 0xFFFFFFFFu;
        }

        private static uint ComputeAdler32(byte[] data, int length)
        {
            const uint ModAdler = 65521u;
            uint s1 = 1u;
            uint s2 = 0u;
            int offset = 0;
            while (offset < length)
            {
                int chunk = length - offset;
                if (chunk > 5550) chunk = 5550;
                int end = offset + chunk;
                for (int i = offset; i < end; i++)
                {
                    s1 += data[i];
                    s2 += s1;
                }
                s1 %= ModAdler;
                s2 %= ModAdler;
                offset = end;
            }
            return (s2 << 16) | s1;
        }

        private static void WriteUInt32BE(Stream s, uint value)
        {
            s.WriteByte((byte)((value >> 24) & 0xFF));
            s.WriteByte((byte)((value >> 16) & 0xFF));
            s.WriteByte((byte)((value >> 8) & 0xFF));
            s.WriteByte((byte)(value & 0xFF));
        }

        private static uint ReadUInt32BE(byte[] buf, int offset)
        {
            return ((uint)buf[offset] << 24)
                 | ((uint)buf[offset + 1] << 16)
                 | ((uint)buf[offset + 2] << 8)
                 | buf[offset + 3];
        }

        private static void WriteChunk(Stream s, string chunkType, byte[] data, int length)
        {
            byte[] typeBytes = Encoding.ASCII.GetBytes(chunkType);
            WriteUInt32BE(s, (uint)length);
            s.Write(typeBytes, 0, 4);
            if (length > 0) s.Write(data, 0, length);
            uint crc = ComputeCrc(typeBytes, 0, data, length);
            WriteUInt32BE(s, crc);
        }

        public static void WriteRgbaPng(string path, int width, int height, byte[] rgba)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException("width");
            int stride = width * 4;
            int rawStride = stride + 1;
            int rawLen = rawStride * height;
            if (rgba == null || rgba.Length < stride * height) throw new ArgumentException("rgba buffer too small");

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            byte[] raw = new byte[rawLen];
            for (int y = 0; y < height; y++)
            {
                int dst = y * rawStride;
                raw[dst] = 0; // Filter None
                Buffer.BlockCopy(rgba, y * stride, raw, dst + 1, stride);
            }

            byte[] idat;
            using (var ms = new MemoryStream())
            {
                // zlib header (CM=8, CINFO=7, FCHECK so 0x7801 % 31 == 0)
                ms.WriteByte(0x78);
                ms.WriteByte(0x01);
                using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, true))
                {
                    deflate.Write(raw, 0, rawLen);
                }
                WriteUInt32BE(ms, ComputeAdler32(raw, rawLen));
                idat = ms.ToArray();
            }

            byte[] ihdr = new byte[13];
            ihdr[0] = (byte)((width >> 24) & 0xFF);
            ihdr[1] = (byte)((width >> 16) & 0xFF);
            ihdr[2] = (byte)((width >> 8) & 0xFF);
            ihdr[3] = (byte)(width & 0xFF);
            ihdr[4] = (byte)((height >> 24) & 0xFF);
            ihdr[5] = (byte)((height >> 16) & 0xFF);
            ihdr[6] = (byte)((height >> 8) & 0xFF);
            ihdr[7] = (byte)(height & 0xFF);
            ihdr[8] = 8; // bit depth
            ihdr[9] = 6; // color type RGBA
            ihdr[10] = 0; // compression
            ihdr[11] = 0; // filter
            ihdr[12] = 0; // interlace

            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(Signature, 0, Signature.Length);
                WriteChunk(fs, "IHDR", ihdr, ihdr.Length);
                WriteChunk(fs, "IDAT", idat, idat.Length);
                WriteChunk(fs, "IEND", new byte[0], 0);
            }
            TimelapseJsonCodec.AtomicReplace(tmp, path);
        }

        public static bool TryReadRgbaPng(string path, out int width, out int height, out byte[] rgba)
        {
            width = 0;
            height = 0;
            rgba = null;
            try
            {
                if (!File.Exists(path)) return false;
                byte[] file = File.ReadAllBytes(path);
                if (file.Length < 33) return false;
                for (int i = 0; i < 8; i++)
                {
                    if (file[i] != Signature[i]) return false;
                }

                int pos = 8;
                bool hasIhdr = false;
                using (var idatStream = new MemoryStream())
                {
                    while (pos + 12 <= file.Length)
                    {
                        uint len = ReadUInt32BE(file, pos);
                        if (len > (uint)(file.Length - pos - 12)) return false;
                        int typePos = pos + 4;
                        int dataPos = pos + 8;

                        if (file[typePos] == 'I' && file[typePos + 1] == 'H' && file[typePos + 2] == 'D' && file[typePos + 3] == 'R')
                        {
                            if (len < 13) return false;
                            width = (int)ReadUInt32BE(file, dataPos);
                            height = (int)ReadUInt32BE(file, dataPos + 4);
                            byte bitDepth = file[dataPos + 8];
                            byte colorType = file[dataPos + 9];
                            byte interlace = file[dataPos + 12];
                            if (width <= 0 || height <= 0 || width > 4096 || height > 4096) return false;
                            if (bitDepth != 8 || colorType != 6 || interlace != 0) return false;
                            hasIhdr = true;
                        }
                        else if (file[typePos] == 'I' && file[typePos + 1] == 'D' && file[typePos + 2] == 'A' && file[typePos + 3] == 'T')
                        {
                            idatStream.Write(file, dataPos, (int)len);
                        }
                        else if (file[typePos] == 'I' && file[typePos + 1] == 'E' && file[typePos + 2] == 'N' && file[typePos + 3] == 'D')
                        {
                            break;
                        }

                        pos = dataPos + (int)len + 4;
                    }

                    if (!hasIhdr) return false;
                    byte[] compressed = idatStream.ToArray();
                    if (compressed.Length < 6) return false;

                    int stride = width * 4;
                    int rawStride = stride + 1;
                    int rawLen = rawStride * height;
                    byte[] raw = new byte[rawLen];
                    using (var compMs = new MemoryStream(compressed, 2, compressed.Length - 2))
                    using (var deflate = new DeflateStream(compMs, CompressionMode.Decompress))
                    {
                        int total = 0;
                        while (total < rawLen)
                        {
                            int n = deflate.Read(raw, total, rawLen - total);
                            if (n <= 0) break;
                            total += n;
                        }
                        if (total != rawLen) return false;
                    }

                    rgba = new byte[stride * height];
                    for (int y = 0; y < height; y++)
                    {
                        int src = y * rawStride;
                        if (raw[src] != 0) return false;
                        Buffer.BlockCopy(raw, src + 1, rgba, y * stride, stride);
                    }
                    return true;
                }
            }
            catch
            {
                width = 0;
                height = 0;
                rgba = null;
                return false;
            }
        }
    }

    // Zero-dependency GIF89a animated encoder with global 256-color palette
    // (216-color cube + 40 top scene colors), 15-bit LUT quantization, and variable-length LZW.
    public static class TimelapseGifEncoder
    {
        public static bool ExportGif(
            string outputPath,
            int frameCount,
            Func<int, byte[]> frameProvider,
            int srcWidth,
            int srcHeight,
            int scale,
            int fps,
            Action<int, int> onProgress,
            Func<bool> isCancelled)
        {
            if (frameCount <= 0 || frameProvider == null || srcWidth <= 0 || srcHeight <= 0) return false;
            if (scale < 1) scale = 1;
            if (scale > 2) scale = 2;
            if (srcWidth * scale > 1200) scale = 1;

            int outW = srcWidth * scale;
            int outH = srcHeight * scale;
            int delayCs = (int)Math.Round(100.0 / Math.Max(1, fps));
            if (delayCs < 4) delayCs = 4;

            // Sample first, middle, and last frames to build an adaptive 256-color palette.
            var sampleIndices = new List<int>(3);
            sampleIndices.Add(0);
            if (frameCount > 2) sampleIndices.Add(frameCount / 2);
            if (frameCount > 1) sampleIndices.Add(frameCount - 1);

            var palette = new byte[256 * 3];
            BuildPalette(palette, frameProvider, sampleIndices, srcWidth, srcHeight);
            byte[] lut = BuildColorLut(palette);

            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmp = outputPath + ".tmp";
            var indexed = new byte[outW * outH];
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // Header: GIF89a
                byte[] header = Encoding.ASCII.GetBytes("GIF89a");
                fs.Write(header, 0, header.Length);

                // Logical Screen Descriptor
                WriteUInt16LE(fs, (ushort)outW);
                WriteUInt16LE(fs, (ushort)outH);
                fs.WriteByte(0xF7); // Global color table flag=1, color res=7 (8-bit), sort=0, size=7 (256 colors)
                fs.WriteByte(0x00); // background color index
                fs.WriteByte(0x00); // pixel aspect ratio

                // Global Color Table
                fs.Write(palette, 0, palette.Length);

                // NETSCAPE2.0 looping extension (infinite loop)
                fs.WriteByte(0x21);
                fs.WriteByte(0xFF);
                fs.WriteByte(0x0B);
                byte[] netscape = Encoding.ASCII.GetBytes("NETSCAPE2.0");
                fs.Write(netscape, 0, netscape.Length);
                fs.WriteByte(0x03);
                fs.WriteByte(0x01);
                WriteUInt16LE(fs, 0);
                fs.WriteByte(0x00);

                var lzw = new LzwWriter(fs);
                for (int i = 0; i < frameCount; i++)
                {
                    if (isCancelled != null && isCancelled())
                    {
                        fs.Close();
                        TryDelete(tmp);
                        return false;
                    }

                    byte[] rgba = frameProvider(i);
                    if (rgba == null || rgba.Length < srcWidth * srcHeight * 4) continue;

                    QuantizeScaled(rgba, srcWidth, srcHeight, scale, lut, indexed);

                    // Graphic Control Extension
                    fs.WriteByte(0x21);
                    fs.WriteByte(0xF9);
                    fs.WriteByte(0x04);
                    fs.WriteByte(0x04); // disposal method 1 (do not dispose)
                    WriteUInt16LE(fs, (ushort)delayCs);
                    fs.WriteByte(0x00);
                    fs.WriteByte(0x00);

                    // Image Descriptor
                    fs.WriteByte(0x2C);
                    WriteUInt16LE(fs, 0);
                    WriteUInt16LE(fs, 0);
                    WriteUInt16LE(fs, (ushort)outW);
                    WriteUInt16LE(fs, (ushort)outH);
                    fs.WriteByte(0x00); // no local color table

                    lzw.Encode(indexed, outW * outH);
                    if (onProgress != null) onProgress(i + 1, frameCount);
                }

                // GIF Trailer
                fs.WriteByte(0x3B);
            }

            TimelapseJsonCodec.AtomicReplace(tmp, outputPath);
            return true;
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        private static void WriteUInt16LE(Stream s, ushort value)
        {
            s.WriteByte((byte)(value & 0xFF));
            s.WriteByte((byte)((value >> 8) & 0xFF));
        }

        private static void BuildPalette(byte[] palette, Func<int, byte[]> frameProvider, List<int> sampleIndices, int width, int height)
        {
            // First 216 entries: 6x6x6 uniform RGB cube
            int idx = 0;
            for (int r = 0; r < 6; r++)
            {
                for (int g = 0; g < 6; g++)
                {
                    for (int b = 0; b < 6; b++)
                    {
                        palette[idx * 3] = (byte)(r * 51);
                        palette[idx * 3 + 1] = (byte)(g * 51);
                        palette[idx * 3 + 2] = (byte)(b * 51);
                        idx++;
                    }
                }
            }

            // Remaining 40 entries: most frequent sampled colors far from the 6x6x6 grid
            var hist = new Dictionary<int, int>(4096);
            int totalPixels = width * height;
            int step = Math.Max(1, totalPixels / 25000);
            for (int s = 0; s < sampleIndices.Count; s++)
            {
                byte[] rgba = frameProvider(sampleIndices[s]);
                if (rgba == null || rgba.Length < totalPixels * 4) continue;
                for (int p = 0; p < totalPixels; p += step)
                {
                    int o = p * 4;
                    int r = rgba[o] & 0xF8;
                    int g = rgba[o + 1] & 0xF8;
                    int b = rgba[o + 2] & 0xF8;
                    int key = (r << 16) | (g << 8) | b;
                    int count;
                    hist.TryGetValue(key, out count);
                    hist[key] = count + 1;
                }
            }

            var ranked = new List<KeyValuePair<int, int>>(hist);
            ranked.Sort((a, b) => b.Value.CompareTo(a.Value));

            for (int i = 0; i < ranked.Count && idx < 256; i++)
            {
                int key = ranked[i].Key;
                int cr = (key >> 16) & 0xFF;
                int cg = (key >> 8) & 0xFF;
                int cb = key & 0xFF;

                bool tooClose = false;
                for (int j = 0; j < idx; j++)
                {
                    int dr = cr - palette[j * 3];
                    int dg = cg - palette[j * 3 + 1];
                    int db = cb - palette[j * 3 + 2];
                    if (dr * dr + dg * dg + db * db < 380)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                palette[idx * 3] = (byte)cr;
                palette[idx * 3 + 1] = (byte)cg;
                palette[idx * 3 + 2] = (byte)cb;
                idx++;
            }

            while (idx < 256)
            {
                palette[idx * 3] = 0;
                palette[idx * 3 + 1] = 0;
                palette[idx * 3 + 2] = 0;
                idx++;
            }
        }

        private static byte[] BuildColorLut(byte[] palette)
        {
            var lut = new byte[32768];
            for (int r5 = 0; r5 < 32; r5++)
            {
                int r = (r5 << 3) | (r5 >> 2);
                for (int g5 = 0; g5 < 32; g5++)
                {
                    int g = (g5 << 3) | (g5 >> 2);
                    for (int b5 = 0; b5 < 32; b5++)
                    {
                        int b = (b5 << 3) | (b5 >> 2);
                        int bestIdx = 0;
                        int bestDist = int.MaxValue;
                        for (int p = 0; p < 256; p++)
                        {
                            int dr = r - palette[p * 3];
                            int dg = g - palette[p * 3 + 1];
                            int db = b - palette[p * 3 + 2];
                            int dist = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                bestIdx = p;
                                if (dist == 0) break;
                            }
                        }
                        lut[(r5 << 10) | (g5 << 5) | b5] = (byte)bestIdx;
                    }
                }
            }
            return lut;
        }

        private static void QuantizeScaled(byte[] rgba, int srcW, int srcH, int scale, byte[] lut, byte[] dst)
        {
            if (scale == 1)
            {
                int n = srcW * srcH;
                for (int i = 0; i < n; i++)
                {
                    int o = i * 4;
                    int k = ((rgba[o] >> 3) << 10) | ((rgba[o + 1] >> 3) << 5) | (rgba[o + 2] >> 3);
                    dst[i] = lut[k];
                }
                return;
            }

            int dstW = srcW * 2;
            for (int y = 0; y < srcH; y++)
            {
                int srcRow = y * srcW;
                int dstRow0 = (y * 2) * dstW;
                int dstRow1 = dstRow0 + dstW;
                for (int x = 0; x < srcW; x++)
                {
                    int o = (srcRow + x) * 4;
                    int k = ((rgba[o] >> 3) << 10) | ((rgba[o + 1] >> 3) << 5) | (rgba[o + 2] >> 3);
                    byte ci = lut[k];
                    int dx = x * 2;
                    dst[dstRow0 + dx] = ci;
                    dst[dstRow0 + dx + 1] = ci;
                    dst[dstRow1 + dx] = ci;
                    dst[dstRow1 + dx + 1] = ci;
                }
            }
        }

        private sealed class LzwWriter
        {
            private const int MinCodeSize = 8;
            private const int ClearCode = 1 << MinCodeSize;
            private const int EndCode = ClearCode + 1;
            private const int MaxDictSize = 4096;
            private const int HashSize = 8192;

            private readonly Stream stream;
            private readonly int[] hashKeys = new int[HashSize];
            private readonly short[] hashVals = new short[HashSize];
            private readonly byte[] block = new byte[255];

            private int blockLen;
            private int bitBuffer;
            private int bitCount;
            private int codeSize;
            private int nextCode;

            internal LzwWriter(Stream stream)
            {
                this.stream = stream;
            }

            internal void Encode(byte[] pixels, int length)
            {
                stream.WriteByte(MinCodeSize);
                blockLen = 0;
                bitBuffer = 0;
                bitCount = 0;
                ResetTable();
                WriteCode(ClearCode);

                if (length <= 0)
                {
                    WriteCode(EndCode);
                    FlushBits();
                    FlushBlock();
                    stream.WriteByte(0x00);
                    return;
                }

                int ent = pixels[0];
                for (int i = 1; i < length; i++)
                {
                    int c = pixels[i];
                    int key = (ent << 8) | c;
                    int slot = Hash(key);
                    bool found = false;
                    while (true)
                    {
                        short val = hashVals[slot];
                        if (val < 0) break;
                        if (hashKeys[slot] == key)
                        {
                            ent = val;
                            found = true;
                            break;
                        }
                        slot = (slot + 1) & (HashSize - 1);
                    }

                    if (!found)
                    {
                        WriteCode(ent);
                        if (nextCode < MaxDictSize)
                        {
                            if (nextCode == (1 << codeSize) && codeSize < 12)
                            {
                                codeSize++;
                            }
                            hashKeys[slot] = key;
                            hashVals[slot] = (short)nextCode;
                            nextCode++;
                        }
                        else
                        {
                            WriteCode(ClearCode);
                            ResetTable();
                        }
                        ent = c;
                    }
                }

                WriteCode(ent);
                WriteCode(EndCode);
                FlushBits();
                FlushBlock();
                stream.WriteByte(0x00);
            }

            private static int Hash(int key)
            {
                return ((key * 40503) ^ (key >> 4)) & (HashSize - 1);
            }

            private void ResetTable()
            {
                for (int i = 0; i < HashSize; i++) hashVals[i] = -1;
                codeSize = MinCodeSize + 1;
                nextCode = EndCode + 1;
            }

            private void WriteCode(int code)
            {
                bitBuffer |= (code << bitCount);
                bitCount += codeSize;
                while (bitCount >= 8)
                {
                    block[blockLen++] = (byte)(bitBuffer & 0xFF);
                    bitBuffer >>= 8;
                    bitCount -= 8;
                    if (blockLen == 255) FlushBlock();
                }
            }

            private void FlushBits()
            {
                while (bitCount > 0)
                {
                    block[blockLen++] = (byte)(bitBuffer & 0xFF);
                    bitBuffer >>= 8;
                    bitCount -= 8;
                    if (blockLen == 255) FlushBlock();
                }
            }

            private void FlushBlock()
            {
                if (blockLen == 0) return;
                stream.WriteByte((byte)blockLen);
                stream.Write(block, 0, blockLen);
                blockLen = 0;
            }
        }
    }
}
