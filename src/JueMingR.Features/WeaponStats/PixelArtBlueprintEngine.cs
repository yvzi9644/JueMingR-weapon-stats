using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using JueMingR.Features.Blueprint;

namespace JueMingR.Features.WeaponStats
{
    public enum PixelArtCarrierMode : byte
    {
        Tiles = 0,
        Walls = 1,
        Mixed = 2
    }

    public enum PixelArtPaletteMode : byte
    {
        EasyCommon = 0,
        SingleBlockPaint = 1,
        NaturalNoPaint = 2,
        MaxFidelity = 3
    }

    public enum PixelArtDitherMode : byte
    {
        None = 0,
        Soft = 1,
        FloydSteinberg = 2
    }

    public enum PixelArtColorBasis : byte
    {
        RealTexture = 0,
        MapColor = 1
    }

    public enum PixelArtProgressionEra : byte
    {
        PreBoss = 0,
        PreHardmode = 1,
        EarlyHardmode = 2,
        PostMech = 3,
        PostPlantera = 4,
        All = 5
    }

    public struct PixelArtPaletteEntry
    {
        public ushort Id;
        public byte PaintId;
        public bool IsWall;
        public byte R;
        public byte G;
        public byte B;
        public float LabL;
        public float LabA;
        public float LabB;
        public float LabC;
        public string BlockName;
        public string PaintName;
    }

    public struct PixelArtMaterialSummary
    {
        public string Name;
        public int Count;
        public bool IsPaint;
        public int MaterialId;
        public bool IsWall;
    }

    public sealed class PixelArtConversionResult
    {
        public int Width;
        public int Height;
        public int SolidCellCount;
        public PixelArtCarrierMode CarrierMode;
        public PixelArtProgressionEra ProgressionEra = PixelArtProgressionEra.All;
        public bool Fullbright;
        public CaptureCell[] Cells = Array.Empty<CaptureCell>();
        // Packed ABGR (matches XNA Color.PackedValue: (A << 24) | (B << 16) | (G << 8) | R)
        public uint[] PreviewRgba = Array.Empty<uint>();
        public readonly List<PixelArtMaterialSummary> TopBlocks = new List<PixelArtMaterialSummary>(8);
        public readonly List<PixelArtMaterialSummary> TopPaints = new List<PixelArtMaterialSummary>(8);
        public int DistinctBlockTypes;
        public int DistinctPaintTypes;
        public int PaletteColorCount;
        public float AverageDeltaE;

        // Produces a valid HelperBlueprintJson document compatible with JueMingR's blueprint importer.
        public string BuildHelperBlueprintJson(string name)
        {
            string safeName = string.IsNullOrWhiteSpace(name) ? "像素画蓝图" : name.Trim();
            var sb = new StringBuilder(Math.Max(1024, Cells.Length * 96));
            sb.Append("{\"name\":\"");
            AppendJsonEscaped(sb, safeName);
            sb.Append("\",\"width\":").Append(Width.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"height\":").Append(Height.ToString(CultureInfo.InvariantCulture));

            var tileCells = new List<CaptureCell>(Cells.Length);
            var wallCells = new List<CaptureCell>(Cells.Length);
            for (int i = 0; i < Cells.Length; i++)
            {
                CaptureCell c = Cells[i];
                if ((c.Layers & CaptureLayer.Tile) != 0)
                {
                    tileCells.Add(c);
                }
                if ((c.Layers & CaptureLayer.Wall) != 0)
                {
                    wallCells.Add(c);
                }
            }

            if (tileCells.Count > 0)
            {
                sb.Append(",\"tiles\":[");
                for (int i = 0; i < tileCells.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    CaptureCell c = tileCells[i];
                    sb.Append("{\"x\":").Append(c.X.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"y\":").Append(c.Y.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"tileType\":").Append(c.TileType.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"frameX\":0,\"frameY\":0")
                      .Append(",\"color\":").Append(c.TilePaint.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"slope\":0,\"isHalfBrick\":false,\"inActive\":false")
                      .Append(",\"fullbright\":").Append(c.FullbrightTile ? "true" : "false")
                      .Append(",\"invisible\":false}");
                }
                sb.Append(']');
            }

            if (wallCells.Count > 0)
            {
                sb.Append(",\"walls\":[");
                for (int i = 0; i < wallCells.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    CaptureCell c = wallCells[i];
                    sb.Append("{\"x\":").Append(c.X.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"y\":").Append(c.Y.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"wallType\":").Append(c.WallType.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"color\":").Append(c.WallPaint.ToString(CultureInfo.InvariantCulture))
                      .Append(",\"fullbright\":").Append(c.FullbrightWall ? "true" : "false")
                      .Append(",\"invisible\":false}");
                }
                sb.Append(']');
            }

            sb.Append('}');

            return sb.ToString();
        }

        private static void AppendJsonEscaped(StringBuilder sb, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32)
                        {
                            sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
        }
    }

    // Reusable LabL-sorted palette with a lock-free 6-6-6 RGB lookup cache.
    // Eliminates repeated sorting and CIEDE2000 evaluation across option switches.
    public sealed class PixelArtPreparedPalette
    {
        public readonly PixelArtPaletteEntry[] SortedEntries;
        // Packed entry: 0 = uncached; otherwise (deltaETenths << 20) | (index + 1).
        internal readonly int[] Rgb6Cache;

        public PixelArtPreparedPalette(IReadOnlyList<PixelArtPaletteEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                SortedEntries = Array.Empty<PixelArtPaletteEntry>();
                Rgb6Cache = Array.Empty<int>();
                return;
            }

            var sorted = new PixelArtPaletteEntry[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                PixelArtPaletteEntry e = entries[i];
                if (e.LabC <= 0f && (e.LabA != 0f || e.LabB != 0f))
                {
                    e.LabC = (float)Math.Sqrt(e.LabA * e.LabA + e.LabB * e.LabB);
                }
                sorted[i] = e;
            }
            Array.Sort(sorted, CompareLabL);
            SortedEntries = sorted;
            Rgb6Cache = new int[64 * 64 * 64];
        }

        private static int CompareLabL(PixelArtPaletteEntry a, PixelArtPaletteEntry b)
        {
            return a.LabL.CompareTo(b.LabL);
        }
    }

    // Pure C# 7.3 image-to-Terraria-pixel-art quantization engine.
    // Downsamples via area-average box filter, matches in CIE Lab perceptual color space,
    // and optionally applies clamped Floyd-Steinberg dithering.
    public static class PixelArtBlueprintEngine
    {
        public const int MinWidth = 8;
        public const int MaxWidth = 300;
        public const int MaxHeight = 300;

        private static readonly double[] SrgbToLinearLut = BuildSrgbToLinearLut();

        private static double[] BuildSrgbToLinearLut()
        {
            var lut = new double[256];
            for (int i = 0; i < 256; i++)
            {
                lut[i] = LinearizeSrgb(i / 255.0);
            }
            return lut;
        }

        private static float LinearToSrgbFloat(double linear)
        {
            if (linear <= 0.0) return 0f;
            if (linear >= 1.0) return 255f;
            double s = linear <= 0.0031308
                ? (12.92 * linear)
                : (1.055 * Math.Pow(linear, 1.0 / 2.4) - 0.055);
            return (float)(s * 255.0);
        }

        public static void RgbToLab(byte r, byte g, byte b, out float labL, out float labA, out float labB)
        {
            double sr = LinearizeSrgb(r / 255.0);
            double sg = LinearizeSrgb(g / 255.0);
            double sb = LinearizeSrgb(b / 255.0);

            // sRGB -> CIE XYZ (D65 reference white)
            double x = (sr * 0.4124564 + sg * 0.3575761 + sb * 0.1804375) / 0.95047;
            double y = (sr * 0.2126729 + sg * 0.7151522 + sb * 0.0721750) / 1.00000;
            double z = (sr * 0.0193339 + sg * 0.1191920 + sb * 0.9503041) / 1.08883;

            double fx = LabPivot(x);
            double fy = LabPivot(y);
            double fz = LabPivot(z);

            labL = (float)(116.0 * fy - 16.0);
            labA = (float)(500.0 * (fx - fy));
            labB = (float)(200.0 * (fy - fz));
        }

        private static double LinearizeSrgb(double v)
        {
            return v <= 0.04045 ? (v / 12.92) : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        private static double LabPivot(double t)
        {
            return t > 0.008856451679035631 ? Math.Pow(t, 1.0 / 3.0) : (7.787037037037037 * t + 16.0 / 116.0);
        }

        public static void ApplyTerrariaPaintRgb(
            byte baseR,
            byte baseG,
            byte baseB,
            byte paintId,
            byte paintR,
            byte paintG,
            byte paintB,
            out byte outR,
            out byte outG,
            out byte outB)
        {
            if (paintId == 0)
            {
                outR = baseR;
                outG = baseG;
                outB = baseB;
                return;
            }

            float maxC = Math.Max(baseR, Math.Max(baseG, baseB));
            float lum = maxC / 255f;

            if (paintId >= 1 && paintId <= 12)
            {
                // Regular paint: pastel tint over original luminance
                float pr = paintR * lum;
                float pg = paintG * lum;
                float pb = paintB * lum;
                outR = ClampByte(pr * 0.50f + baseR * 0.50f);
                outG = ClampByte(pg * 0.50f + baseG * 0.50f);
                outB = ClampByte(pb * 0.50f + baseB * 0.50f);
                return;
            }

            if (paintId >= 13 && paintId <= 24)
            {
                // Deep paint: full chroma modulation
                outR = ClampByte(paintR * lum);
                outG = ClampByte(paintG * lum);
                outB = ClampByte(paintB * lum);
                return;
            }

            switch (paintId)
            {
                case 25: // Black Paint (WorldGen.paintColor(25) = 75,75,75)
                    float bkTarget = 75f * lum;
                    outR = ClampByte(bkTarget);
                    outG = ClampByte(bkTarget);
                    outB = ClampByte(bkTarget);
                    return;
                case 26: // White Paint (255,255,255)
                    outR = ClampByte(maxC);
                    outG = ClampByte(maxC);
                    outB = ClampByte(maxC);
                    return;
                case 27: // Gray Paint (175,175,175)
                    float gTarget = 175f * lum;
                    outR = ClampByte(gTarget);
                    outG = ClampByte(gTarget);
                    outB = ClampByte(gTarget);
                    return;
                case 28: // Brown Paint (WorldGen.paintColor(28) = 255,178,125)
                    outR = ClampByte(255f * lum);
                    outG = ClampByte(178f * lum);
                    outB = ClampByte(125f * lum);
                    return;
                case 29: // Shadow Paint
                    float shTarget = 20f * lum;
                    outR = ClampByte(shTarget);
                    outG = ClampByte(shTarget);
                    outB = ClampByte(shTarget);
                    return;
                case 30: // Negative Paint
                    outR = (byte)(255 - baseR);
                    outG = (byte)(255 - baseG);
                    outB = (byte)(255 - baseB);
                    return;
                default:
                    outR = baseR;
                    outG = baseG;
                    outB = baseB;
                    return;
            }
        }

        public static void ComputeTargetSize(int srcWidth, int srcHeight, int desiredWidth, out int outWidth, out int outHeight)
        {
            outWidth = Math.Max(MinWidth, Math.Min(MaxWidth, desiredWidth));
            if (srcWidth <= 0 || srcHeight <= 0)
            {
                outHeight = outWidth;
                return;
            }
            outHeight = (int)Math.Round((double)srcHeight * outWidth / srcWidth);
            if (outHeight < 1) outHeight = 1;
            if (outHeight > MaxHeight)
            {
                outHeight = MaxHeight;
                outWidth = Math.Max(1, Math.Min(MaxWidth, (int)Math.Round((double)srcWidth * outHeight / srcHeight)));
            }
        }

        public static PixelArtConversionResult Convert(
            int srcWidth,
            int srcHeight,
            byte[] srcRgba,
            int targetWidth,
            IReadOnlyList<PixelArtPaletteEntry> palette,
            PixelArtCarrierMode carrierMode,
            PixelArtDitherMode ditherMode,
            bool fullbright)
        {
            var prepared = new PixelArtPreparedPalette(palette);
            return Convert(srcWidth, srcHeight, srcRgba, targetWidth, prepared, carrierMode, ditherMode, fullbright, null);
        }

        public static PixelArtConversionResult Convert(
            int srcWidth,
            int srcHeight,
            byte[] srcRgba,
            int targetWidth,
            PixelArtPreparedPalette prepared,
            PixelArtCarrierMode carrierMode,
            PixelArtDitherMode ditherMode,
            bool fullbright,
            Func<bool> isCancelled)
        {
            var result = new PixelArtConversionResult
            {
                CarrierMode = carrierMode,
                Fullbright = fullbright
            };

            if (srcWidth <= 0 || srcHeight <= 0 || srcRgba == null || srcRgba.Length < srcWidth * srcHeight * 4 ||
                prepared == null || prepared.SortedEntries.Length == 0)
            {
                return result;
            }

            PixelArtPaletteEntry[] sortedPalette = prepared.SortedEntries;
            int[] rgb6Cache = prepared.Rgb6Cache;

            int outW;
            int outH;
            ComputeTargetSize(srcWidth, srcHeight, targetWidth, out outW, out outH);
            result.Width = outW;
            result.Height = outH;

            int pixelCount = outW * outH;
            float[] rBuf = new float[pixelCount];
            float[] gBuf = new float[pixelCount];
            float[] bBuf = new float[pixelCount];
            bool[] solidMask = new bool[pixelCount];

            // Gamma-correct linear-light area-average (box filter) resampling
            for (int y = 0; y < outH; y++)
            {
                if ((y & 7) == 0 && isCancelled != null && isCancelled()) return null;

                int y0 = (int)((long)y * srcHeight / outH);
                int y1 = (int)((long)(y + 1) * srcHeight / outH);
                if (y1 <= y0) y1 = Math.Min(srcHeight, y0 + 1);

                for (int x = 0; x < outW; x++)
                {
                    int x0 = (int)((long)x * srcWidth / outW);
                    int x1 = (int)((long)(x + 1) * srcWidth / outW);
                    if (x1 <= x0) x1 = Math.Min(srcWidth, x0 + 1);

                    double sumR = 0.0;
                    double sumG = 0.0;
                    double sumB = 0.0;
                    double sumA = 0.0;
                    int samples = 0;

                    for (int sy = y0; sy < y1; sy++)
                    {
                        int rowOffset = sy * srcWidth * 4;
                        for (int sx = x0; sx < x1; sx++)
                        {
                            int idx = rowOffset + sx * 4;
                            byte a = srcRgba[idx + 3];
                            sumA += a;
                            if (a > 0)
                            {
                                double w = a / 255.0;
                                sumR += SrgbToLinearLut[srcRgba[idx]] * w;
                                sumG += SrgbToLinearLut[srcRgba[idx + 1]] * w;
                                sumB += SrgbToLinearLut[srcRgba[idx + 2]] * w;
                            }
                            samples++;
                        }
                    }

                    int dst = y * outW + x;
                    double avgA = samples > 0 ? (sumA / samples) : 0.0;
                    if (avgA >= 128.0 && sumA > 0.001)
                    {
                        double norm = sumA / 255.0;
                        solidMask[dst] = true;
                        rBuf[dst] = LinearToSrgbFloat(sumR / norm);
                        gBuf[dst] = LinearToSrgbFloat(sumG / norm);
                        bBuf[dst] = LinearToSrgbFloat(sumB / norm);
                    }
                }
            }

            var cellList = new List<CaptureCell>(pixelCount);
            uint[] previewRgba = new uint[pixelCount];
            int[] chosenIndices = new int[pixelCount];
            var blockCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var blockMeta = new Dictionary<string, int>(StringComparer.Ordinal);
            var paintCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var paintMeta = new Dictionary<string, int>(StringComparer.Ordinal);

            // Reused finalist buffers for two-stage Lab -> CIEDE2000 lookup (zero per-pixel allocations).
            const int finalistCapacity = 16;
            int[] topIdx = new int[finalistCapacity];
            float[] topDist = new float[finalistCapacity];

            bool dither = ditherMode != PixelArtDitherMode.None;
            float ditherStrength = ditherMode == PixelArtDitherMode.Soft ? 0.55f : 0.90f;
            float ditherClamp = ditherMode == PixelArtDitherMode.Soft ? 36f : 56f;
            double sumDeltaE = 0.0;
            int solidCount = 0;

            for (int y = 0; y < outH; y++)
            {
                if ((y & 7) == 0 && isCancelled != null && isCancelled()) return null;

                bool reverse = dither && ((y & 1) == 1);
                int xStart = reverse ? (outW - 1) : 0;
                int xEnd = reverse ? -1 : outW;
                int dir = reverse ? -1 : 1;

                for (int x = xStart; x != xEnd; x += dir)
                {
                    int idx = y * outW + x;
                    if (!solidMask[idx])
                    {
                        previewRgba[idx] = 0u;
                        chosenIndices[idx] = -1;
                        continue;
                    }

                    byte curR = ClampByte(rBuf[idx]);
                    byte curG = ClampByte(gBuf[idx]);
                    byte curB = ClampByte(bBuf[idx]);

                    int key6 = ((curR >> 2) << 12) | ((curG >> 2) << 6) | (curB >> 2);
                    int packed = rgb6Cache[key6];
                    int matchIndex;
                    float matchDeltaE;
                    if (packed != 0)
                    {
                        matchIndex = (packed & 0xFFFFF) - 1;
                        matchDeltaE = (packed >> 20) * 0.1f;
                    }
                    else
                    {
                        byte cellR = (byte)((curR & 0xFC) | 2);
                        byte cellG = (byte)((curG & 0xFC) | 2);
                        byte cellB = (byte)((curB & 0xFC) | 2);
                        float l;
                        float a;
                        float bl;
                        RgbToLab(cellR, cellG, cellB, out l, out a, out bl);
                        float bestDeSq;
                        matchIndex = FindNearestPaletteIndexFast(sortedPalette, l, a, bl, topIdx, topDist, out bestDeSq);
                        matchDeltaE = (float)Math.Sqrt(Math.Max(0f, bestDeSq));
                        int deTenths = (int)Math.Round(matchDeltaE * 10f);
                        if (deTenths < 0) deTenths = 0;
                        else if (deTenths > 4095) deTenths = 4095;
                        rgb6Cache[key6] = (deTenths << 20) | (matchIndex + 1);
                    }

                    PixelArtPaletteEntry chosen = sortedPalette[matchIndex];
                    chosenIndices[idx] = matchIndex;
                    previewRgba[idx] = (uint)((255u << 24) | ((uint)chosen.B << 16) | ((uint)chosen.G << 8) | chosen.R);
                    sumDeltaE += matchDeltaE;
                    solidCount++;

                    if (dither)
                    {
                        float er = ClampFloat((rBuf[idx] - chosen.R) * ditherStrength, -ditherClamp, ditherClamp);
                        float eg = ClampFloat((gBuf[idx] - chosen.G) * ditherStrength, -ditherClamp, ditherClamp);
                        float eb = ClampFloat((bBuf[idx] - chosen.B) * ditherStrength, -ditherClamp, ditherClamp);

                        DiffuseError(rBuf, gBuf, bBuf, solidMask, outW, outH, x + dir, y, er, eg, eb, 7f / 16f);
                        DiffuseError(rBuf, gBuf, bBuf, solidMask, outW, outH, x - dir, y + 1, er, eg, eb, 3f / 16f);
                        DiffuseError(rBuf, gBuf, bBuf, solidMask, outW, outH, x, y + 1, er, eg, eb, 5f / 16f);
                        DiffuseError(rBuf, gBuf, bBuf, solidMask, outW, outH, x + dir, y + 1, er, eg, eb, 1f / 16f);
                    }
                }
            }

            // Emit CaptureCells and material counts in deterministic row-major (y, x) order
            for (int y = 0; y < outH; y++)
            {
                for (int x = 0; x < outW; x++)
                {
                    int idx = y * outW + x;
                    int ci = chosenIndices[idx];
                    if (ci < 0) continue;

                    PixelArtPaletteEntry chosen = sortedPalette[ci];
                    var cell = new CaptureCell
                    {
                        X = x,
                        Y = y
                    };

                    bool placeWall = chosen.IsWall || carrierMode == PixelArtCarrierMode.Walls;
                    if (placeWall)
                    {
                        cell.Layers = CaptureLayer.Wall;
                        cell.WallType = chosen.Id;
                        cell.WallPaint = chosen.PaintId;
                        cell.FullbrightWall = fullbright;
                    }
                    else
                    {
                        cell.Layers = CaptureLayer.Tile;
                        cell.TileType = chosen.Id;
                        cell.TilePaint = chosen.PaintId;
                        cell.FullbrightTile = fullbright;
                    }
                    cellList.Add(cell);

                    string bName = string.IsNullOrEmpty(chosen.BlockName)
                        ? ("#" + chosen.Id.ToString(CultureInfo.InvariantCulture))
                        : chosen.BlockName;
                    IncrementCount(blockCounts, bName);
                    if (!blockMeta.ContainsKey(bName))
                    {
                        blockMeta[bName] = placeWall ? (chosen.Id | 0x40000000) : chosen.Id;
                    }

                    if (chosen.PaintId > 0)
                    {
                        string pName = string.IsNullOrEmpty(chosen.PaintName)
                            ? ("油漆#" + chosen.PaintId.ToString(CultureInfo.InvariantCulture))
                            : chosen.PaintName;
                        IncrementCount(paintCounts, pName);
                        if (!paintMeta.ContainsKey(pName))
                        {
                            paintMeta[pName] = chosen.PaintId;
                        }
                    }
                }
            }

            result.Cells = cellList.ToArray();
            result.SolidCellCount = result.Cells.Length;
            result.PreviewRgba = previewRgba;
            result.DistinctBlockTypes = blockCounts.Count;
            result.DistinctPaintTypes = paintCounts.Count;
            result.PaletteColorCount = sortedPalette.Length;
            result.AverageDeltaE = solidCount > 0 ? (float)(sumDeltaE / solidCount) : 0f;
            FillSortedTop(blockCounts, blockMeta, false, result.TopBlocks, 8);
            FillSortedTop(paintCounts, paintMeta, true, result.TopPaints, 8);
            return result;
        }

        // Two-stage lookup: gather top K Euclidean CIE Lab candidates via LabL branch-and-bound,
        // then evaluate exact CIEDE2000 only on those finalists.
        private static int FindNearestPaletteIndexFast(
            PixelArtPaletteEntry[] sortedPalette,
            float l,
            float a,
            float b,
            int[] topIdx,
            float[] topDist,
            out float bestDeltaESq)
        {
            int count = sortedPalette.Length;
            int lo = 0;
            int hi = count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sortedPalette[mid].LabL < l)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            int cap = topIdx.Length;
            int found = 0;
            int worstSlot = 0;
            float worstDist = float.MaxValue;

            ConsiderCandidate(sortedPalette, lo, l, a, b, topIdx, topDist, cap, ref found, ref worstSlot, ref worstDist);

            for (int i = lo - 1; i >= 0; i--)
            {
                float dl = l - sortedPalette[i].LabL;
                if (found == cap && dl * dl >= worstDist) break;
                ConsiderCandidate(sortedPalette, i, l, a, b, topIdx, topDist, cap, ref found, ref worstSlot, ref worstDist);
            }

            for (int i = lo + 1; i < count; i++)
            {
                float dl = sortedPalette[i].LabL - l;
                if (found == cap && dl * dl >= worstDist) break;
                ConsiderCandidate(sortedPalette, i, l, a, b, topIdx, topDist, cap, ref found, ref worstSlot, ref worstDist);
            }

            double c1 = Math.Sqrt((double)a * a + (double)b * b);
            int best = topIdx[0];
            double bestDist = double.MaxValue;
            for (int k = 0; k < found; k++)
            {
                int idx = topIdx[k];
                PixelArtPaletteEntry p = sortedPalette[idx];
                double dist = DeltaE2000Squared(l, a, b, c1, p.LabL, p.LabA, p.LabB, p.LabC);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = idx;
                }
            }

            bestDeltaESq = (float)bestDist;
            return best;
        }

        private static void ConsiderCandidate(
            PixelArtPaletteEntry[] sortedPalette,
            int paletteIndex,
            float l,
            float a,
            float b,
            int[] topIdx,
            float[] topDist,
            int cap,
            ref int found,
            ref int worstSlot,
            ref float worstDist)
        {
            PixelArtPaletteEntry p = sortedPalette[paletteIndex];
            float dl = l - p.LabL;
            float da = a - p.LabA;
            float db = b - p.LabB;
            float dist = dl * dl + da * da + db * db;

            if (found < cap)
            {
                topIdx[found] = paletteIndex;
                topDist[found] = dist;
                if (found == 0 || dist > worstDist)
                {
                    worstDist = dist;
                    worstSlot = found;
                }
                found++;
                return;
            }

            if (dist >= worstDist) return;
            topIdx[worstSlot] = paletteIndex;
            topDist[worstSlot] = dist;

            int newWorst = 0;
            float newWorstDist = topDist[0];
            for (int k = 1; k < cap; k++)
            {
                if (topDist[k] > newWorstDist)
                {
                    newWorstDist = topDist[k];
                    newWorst = k;
                }
            }
            worstSlot = newWorst;
            worstDist = newWorstDist;
        }

        // Standard CIEDE2000 squared perceptual color difference (kL = kC = kH = 1).
        private static double DeltaE2000Squared(double l1, double a1, double b1, double c1, double l2, double a2, double b2, double c2)
        {
            const double pow25To7 = 6103515625.0; // 25^7
            const double rad2Deg = 180.0 / Math.PI;
            const double deg2Rad = Math.PI / 180.0;

            double avgC = 0.5 * (c1 + c2);
            double avgC7 = avgC * avgC;
            avgC7 = avgC7 * avgC7 * avgC7 * avgC;
            double g = 0.5 * (1.0 - Math.Sqrt(avgC7 / (avgC7 + pow25To7)));

            double a1p = (1.0 + g) * a1;
            double a2p = (1.0 + g) * a2;
            double c1p = Math.Sqrt(a1p * a1p + b1 * b1);
            double c2p = Math.Sqrt(a2p * a2p + b2 * b2);

            double h1p = (b1 == 0.0 && a1p == 0.0) ? 0.0 : Math.Atan2(b1, a1p) * rad2Deg;
            if (h1p < 0.0) h1p += 360.0;
            double h2p = (b2 == 0.0 && a2p == 0.0) ? 0.0 : Math.Atan2(b2, a2p) * rad2Deg;
            if (h2p < 0.0) h2p += 360.0;

            double dLp = l2 - l1;
            double dCp = c2p - c1p;

            double dhp;
            double cProd = c1p * c2p;
            if (cProd == 0.0)
            {
                dhp = 0.0;
            }
            else
            {
                double diff = h2p - h1p;
                if (diff > 180.0) diff -= 360.0;
                else if (diff < -180.0) diff += 360.0;
                dhp = diff;
            }

            double dHp = 2.0 * Math.Sqrt(cProd) * Math.Sin(0.5 * dhp * deg2Rad);

            double avgLp = 0.5 * (l1 + l2);
            double avgCp = 0.5 * (c1p + c2p);

            double avgHp;
            if (cProd == 0.0)
            {
                avgHp = h1p + h2p;
            }
            else if (Math.Abs(h1p - h2p) > 180.0)
            {
                avgHp = 0.5 * (h1p + h2p + ((h1p + h2p) < 360.0 ? 360.0 : -360.0));
            }
            else
            {
                avgHp = 0.5 * (h1p + h2p);
            }

            double t = 1.0
                - 0.17 * Math.Cos((avgHp - 30.0) * deg2Rad)
                + 0.24 * Math.Cos((2.0 * avgHp) * deg2Rad)
                + 0.32 * Math.Cos((3.0 * avgHp + 6.0) * deg2Rad)
                - 0.20 * Math.Cos((4.0 * avgHp - 63.0) * deg2Rad);

            double lm50 = avgLp - 50.0;
            double lm50Sq = lm50 * lm50;
            double sl = 1.0 + (0.015 * lm50Sq) / Math.Sqrt(20.0 + lm50Sq);
            double sc = 1.0 + 0.045 * avgCp;
            double sh = 1.0 + 0.015 * avgCp * t;

            double hpDelta = (avgHp - 275.0) / 25.0;
            double dTheta = 30.0 * Math.Exp(-hpDelta * hpDelta);
            double avgCp7 = avgCp * avgCp;
            avgCp7 = avgCp7 * avgCp7 * avgCp7 * avgCp;
            double rc = 2.0 * Math.Sqrt(avgCp7 / (avgCp7 + pow25To7));
            double rt = -Math.Sin(2.0 * dTheta * deg2Rad) * rc;

            double termL = dLp / sl;
            double termC = dCp / sc;
            double termH = dHp / sh;
            return termL * termL + termC * termC + termH * termH + rt * termC * termH;
        }

        private static void DiffuseError(
            float[] rBuf,
            float[] gBuf,
            float[] bBuf,
            bool[] solidMask,
            int w,
            int h,
            int nx,
            int ny,
            float er,
            float eg,
            float eb,
            float weight)
        {
            if (nx < 0 || ny < 0 || nx >= w || ny >= h) return;
            int idx = ny * w + nx;
            if (!solidMask[idx]) return;
            rBuf[idx] += er * weight;
            gBuf[idx] += eg * weight;
            bBuf[idx] += eb * weight;
        }

        private static void IncrementCount(Dictionary<string, int> map, string key)
        {
            int cur;
            map.TryGetValue(key, out cur);
            map[key] = cur + 1;
        }

        private static void FillSortedTop(Dictionary<string, int> map, Dictionary<string, int> metaMap, bool isPaint, List<PixelArtMaterialSummary> dest, int maxItems)
        {
            var temp = new List<PixelArtMaterialSummary>(map.Count);
            foreach (KeyValuePair<string, int> kv in map)
            {
                int packed;
                metaMap.TryGetValue(kv.Key, out packed);
                bool isWall = !isPaint && ((packed & 0x40000000) != 0);
                int matId = packed & 0x3FFFFFFF;
                temp.Add(new PixelArtMaterialSummary
                {
                    Name = kv.Key,
                    Count = kv.Value,
                    IsPaint = isPaint,
                    MaterialId = matId,
                    IsWall = isWall
                });
            }
            temp.Sort(CompareMaterialCountDesc);
            int take = Math.Min(maxItems, temp.Count);
            for (int i = 0; i < take; i++)
            {
                dest.Add(temp[i]);
            }
        }

        private static int CompareMaterialCountDesc(PixelArtMaterialSummary a, PixelArtMaterialSummary b)
        {
            int c = b.Count.CompareTo(a.Count);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)Math.Round(v);
        }

        private static float ClampFloat(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }
}
