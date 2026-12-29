using System;
using System.IO;
using System.Threading;
using JueMingR.Features.Landmarks;
using JueMingR.TerrariaHost.Map;
using Terraria;
using Terraria.ID;
using Terraria.IO;

namespace NativeWorldTextProbe
{
    internal static class TerrainChecks
    {
        private const int Width = 400, Height = 300;

        internal static void Run()
        {
            var tiles = Main.tile;
            var world = Main.ActiveWorldFileData;
            var sections = Main.sectionManager;
            int width = Main.maxTilesX, height = Main.maxTilesY, mode = Main.netMode;
            try
            {
                Main.ActiveWorldFileData = new WorldFileData { UniqueId = Guid.NewGuid() };
                Main.netMode = 0;
                Main.tile = new Tile[Width, Height];
                Main.maxTilesX = Width;
                Main.maxTilesY = Height;
                BuildScene();
                var result = Scan(false);
                Check(result.Length == 6 && Contains(result, LandmarkKind.Island, 32, 40) &&
                    Contains(result, LandmarkKind.Island, 134, 40) && Contains(result, LandmarkKind.Lake, 229, 37) &&
                    Contains(result, LandmarkKind.Island, 155, 190) && Contains(result, LandmarkKind.Lake, 232, 230) &&
                    Contains(result, LandmarkKind.Shimmer, 58, 200), "islands, sky lake and largest connected shimmer");
                Check(TerrainScan.ValidateLive(result), "unchanged terrain cache");
                Main.tile[55, 200].liquid = 0;
                Check(!TerrainScan.ValidateLive(result), "drained surface invalidates cache");
                Main.tile[55, 200].liquid = 255;

                var interrupted = new TerrainScan(Width, Height);
                Check(interrupted.Step(1) == null, "scan yielded on budget");
                Main.ActiveWorldFileData.UniqueId = Guid.NewGuid();
                Reject<InvalidOperationException>(() => interrupted.Step(512));

                Main.netMode = 1;
                Main.sectionManager = new WorldSections(2, 2);
                Main.sectionManager.SetSectionLoaded(1, 0);
                var partial = Scan(true);
                Check(partial.Length == 1 && Contains(partial, LandmarkKind.Lake, 229, 37) &&
                    !Main.sectionManager.SectionLoaded(0, 0), "only synchronized tiles without revealing other sections");
                Check(!TerrainScan.ValidateLive(result), "do not admit full-world cache on client");
                Check(TerrainScan.WithUnseenHistory(partial, result).Length == result.Length,
                    "local host supplements only the missing sections");
                Main.sectionManager.SetAllSectionsLoaded();
                Check(TerrainScan.WithUnseenHistory(Array.Empty<LandmarkBox>(), result).Length == 0,
                    "synchronized negative evidence wins over old terrain");
                Check(Scan(true).Length == result.Length, "synchronized client can see actual terrain");
                FileChecks();
            }
            finally
            {
                Main.tile = tiles;
                Main.ActiveWorldFileData = world;
                Main.maxTilesX = width;
                Main.maxTilesY = height;
                Main.netMode = mode;
                Main.sectionManager = sections;
            }
        }

        private static void BuildScene()
        {
            // Empty sky, a locked gold chest on cloud, a looted sunplate
            // house, a lake and an unrelated cloud with tiny puddles.
            Block(10, 45, 60, 8, TileID.Cloud);
            Block(32, 40, 1, 1, TileID.Containers);
            Main.tile[32, 40].frameX = 2 * 36;
            Block(110, 45, 50, 8, TileID.RainCloud);
            Block(124, 34, 21, 9, TileID.Sunplate);
            Block(205, 44, 56, 8, TileID.SnowCloud);
            Liquid(214, 37, 31, 7, LiquidID.Water);
            Block(310, 45, 50, 8, TileID.Cloud);
            Liquid(311, 42, 12, 3, LiquidID.Water);
            Liquid(331, 42, 10, 3, LiquidID.Water);
            Liquid(370, 22, 27, 15, LiquidID.Water);
            Liquid(44, 200, 23, 6, LiquidID.Shimmer);
            Liquid(67, 206, 15, 7, LiquidID.Shimmer); // diagonal contact is not connected
            Liquid(320, 200, 8, 4, LiquidID.Shimmer);
            // Special seeds can place either kind deep underground.
            Block(130, 195, 50, 9, TileID.Cloud);
            Block(155, 190, 1, 1, TileID.Containers);
            Main.tile[155, 190].frameX = 13 * 36;
            Block(210, 238, 50, 9, TileID.Cloud);
            Liquid(219, 230, 26, 8, LiquidID.Water);
        }

        private static void Block(int left, int top, int width, int height, ushort type)
        {
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                {
                    var tile = Main.tile[x, y] = new Tile { type = type };
                    tile.active(true);
                }
        }

        private static void Liquid(int left, int top, int width, int height, int type)
        {
            for (int x = left; x < left + width; x++)
                for (int y = top; y < top + height; y++)
                {
                    var tile = Main.tile[x, y] = new Tile { liquid = 255 };
                    tile.liquidType(type);
                }
        }

        private static LandmarkBox[] Scan(bool partial)
        {
            const int budget = 257;
            var scan = new TerrainScan(Width, Height, partial);
            LandmarkBox[] result;
            int calls = 0;
            do
            {
                result = scan.Step(budget);
                calls++;
                Check(calls <= Width * Height, "finite scan progress");
            }
            while (result == null);
            Check(calls * budget >= Width * Height, "per-step tile cap");
            foreach (var box in result)
                if (box.Kind == LandmarkKind.Shimmer)
                    Check(box.Left == 44 && box.Right == 66 && box.Bottom == 205, "diagonal pool remains separate");
            return result;
        }

        private static bool Contains(LandmarkBox[] result, LandmarkKind kind, int x, int y)
        {
            foreach (var area in result)
                if (area.Kind == kind && area.Left <= x && x <= area.Right && area.Top <= y && y <= area.Bottom) return true;
            return false;
        }

        private static void FileChecks()
        {
            var id = Guid.NewGuid();
            byte[] data = FileImage(id, out int start);
            var decoded = TerrainScan.Decode(data, id, 20, 6, CancellationToken.None);
            Check(decoded.Length == 1 && Contains(decoded, LandmarkKind.Shimmer, 19, 5), "file RLE shimmer");
            Reject<InvalidDataException>(() => TerrainScan.Decode(data, Guid.NewGuid(), 20, 6, CancellationToken.None));
            Reject<InvalidDataException>(() => TerrainScan.Decode(data, id, 21, 6, CancellationToken.None));
            Reject<OperationCanceledException>(() => TerrainScan.Decode(data, id, 20, 6, new CancellationToken(true)));
            data[start + 4] = 6;
            Reject<InvalidDataException>(() => TerrainScan.Decode(data, id, 20, 6, CancellationToken.None));
        }

        internal static byte[] FileImage(Guid id, out int start)
        {
            byte[] data;
            // Independent in-memory vanilla header prefix and one vertical
            // run per liquid column. No game save path is opened by the test.
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(329);
                writer.Write("relogic".ToCharArray());
                writer.Write((byte)2);
                writer.Write(new byte[12]);
                writer.Write((short)3);
                writer.Write(41);
                writer.Write(95);
                writer.Write(95 + 20 * 5);
                writer.Write((ushort)8);
                writer.Write((byte)0);
                writer.Write("");
                writer.Write("");
                writer.Write(0L);
                writer.Write(id.ToByteArray());
                writer.Write(new byte[20]);
                writer.Write(6);
                writer.Write(20);
                start = (int)output.Position;
                for (int x = 0; x < 20; x++) writer.Write(new byte[] { 73, 1, 128, 255, 5 });
                writer.Write((byte)0);
                data = output.ToArray();
            }
            return data;
        }

        private static void Reject<T>(Action test) where T : Exception
        {
            try { test(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("Terrain: " + message);
        }
    }
}
