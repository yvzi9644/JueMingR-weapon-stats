using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using JueMingR.Features.Exploration;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Map;

namespace NativeWorldTextProbe
{
    internal static class NativeMapSearchChecks
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
        private static Type host;

        internal static void Run()
        {
            string config = Program.ProductionConfiguration;
            host = Assembly.LoadFrom(Path.Combine(Program.Repository, "artifacts/build/" + config +
                "/work/bin/JueMingR.TerrariaHost/x86/" + config + "/net472/JueMingR.TerrariaHost.dll"))
                .GetType("JueMingR.TerrariaHost.Map.NativeMapSearch", true);
            var map = Main.Map; var tiles = Main.tile; var npcs = Main.npc;
            int w = Main.maxTilesX, h = Main.maxTilesY, mode = Main.netMode;
            var sections = Main.sectionManager;
            int chest = -1;
            try
            {
                Main.netMode = 0;
                Main.maxTilesX = Main.maxTilesY = 128;
                Main.Map = new WorldMap(180, 180);
                Main.tile = new Tile[128, 128];
                Main.npc = new NPC[Main.maxNPCs + 1];
                MapHelper.Initialize();
                Require(Can(947) && Can(2) && Can(3) && Can(29) && Can(1291) && Can(306) && !Can(1) && !Can(0), "ID capability");
                CheckOre();
                Put(20, 20, 211, 40); Put(21, 20, 211, 41); Put(22, 20, 211, 0);
                Put(9, 21, 211); Put(118, 20, 211); Put(20, 109, 211); Put(129, 20, 211);
                var wall = new MapTile { Type = MapHelper.wallLookup[1], Light = 255 };
                Main.Map.SetTile(40, 40, ref wall);
                Require(Find("Chlorophyll", 947).Length == 1 && Find("Chlorophyte")[0].Members.Length == 2 &&
                    Find(Lang.GetItemNameValue(947))[0].X == 21, "lookup, ID, item, light, world bounds");
                Put(22, 65, 0); Put(42, 65, 2); Put(62, 65, 1);
                Require(Find("", 2).Length == 2 && Find(Lang.GetItemNameValue(3)).Length == 1, "ordinary and grass drops");
                Put(72, 65, 26); Put(82, 65, 26, 255, 1);
                Require(Find("Altar").Length == 2 && Find("Demon Altar").Length == 1, "distinct atlas options");
                Main.netMode = 1; Main.sectionManager = new WorldSections(1, 1);
                CheckSunflower(false);
                Put(50, 51, 238); Put(51, 50, 238); Put(51, 51, 238);
                foreach (int px in new[] { 40, 60 })
                    foreach (int py in new[] { 40, 60 })
                    {
                        var bulbs = Find("Plantera", 0, px, py);
                        Require(bulbs.Length == 1 && bulbs[0].Members.Length == 3, "remote incomplete bulb from every side");
                    }
                Put(50, 50, 238);
                Require(Find("Plantera")[0].Members.Length == 4 && Find("花苞").Length == 0, "complete object, no nickname");
                Box(30, 1); Box(32, 10);
                Require(Find("Gold Chest").Length == 0 && Find("", 306).Length == 0, "unsynced shared option");
                Main.sectionManager.SetAllSectionsLoaded();
                CheckSunflower(true);
                chest = Chest.CreateChest(32, 32, 7999);
                Main.chest[chest].name = "Vault-Z"; Main.chest[chest].item[0].type = 947;
                var gold = Find("", 306); var named = Find("vault-z");
                Require(gold.Length == 1 && gold[0].X == 31 && gold[0].Members.Length == 4 &&
                    named.Length == 1 && named[0].X == 33 && Find("Chest").Length == 2 &&
                    Find("Chlorophyte").Length == 1 && Find("Vault-Z", 947).Length == 1, "adjacent styles and name, no inventory search");
                CheckNpcs();
                var stale = Start("", 11, 64, 64);
                Main.Map = new WorldMap(128, 128);
                Require(!(bool)host.GetProperty("Current", Flags).GetValue(stale), "map replacement invalidates job");
                Workload();
            }
            finally
            {
                if (chest >= 0) Chest.RemoveChest(chest);
                Main.Map = map; Main.tile = tiles; Main.npc = npcs;
                Main.maxTilesX = w; Main.maxTilesY = h; Main.netMode = mode;
                Main.sectionManager = sections;
            }
        }

        // Reconstructed map memory. The digits were three separate hits
        // on one vein. The six x cells are explored at hover cutoff.
        internal static readonly string[] OreRows = { "...1..2.3.", "111111x.3.", "111111xx3.", "...11111x.",
                              "....1111..", "....111111", "....x11...", ".....x...." };

        private static void CheckOre()
        {
            var original = Main.Map;
            var rows = OreRows;
            Main.sectionManager = new WorldSections(1, 1);
            foreach (int mode in new[] { 0, 1 })
            {
                Main.netMode = mode;
                Main.Map = new WorldMap(128, 128);
                foreach (byte light in new byte[] { 0, 1, 40, 41 })
                {
                    for (int y = 0; y < rows.Length; y++)
                        for (int x = 0; x < rows[y].Length; x++)
                            if (rows[y][x] != '.') Put(30 + x, 30 + y, 211, rows[y][x] == 'x' ? light : (byte)41);
                    var byId = Find("", 947, 36, 27);
                    var byName = Find(Lang.GetItemNameValue(947), 0, 40, 31);
                    if (light == 0)
                    {
                        Require(byId.Length == 3 && byName.Length == 3, "unexplored gap splits the three hits");
                        continue;
                    }
                    Require(byId.Length == 1 && byName.Length == 1 && byId[0].Same(byName[0]) &&
                        byId[0].Members.Length == 40, "one 40-cell chlorophyte vein from either side");
                    int i = 0;
                    for (int x = 0; x < rows[0].Length; x++)
                        for (int y = 0; y < rows.Length; y++)
                            if (rows[y][x] != '.')
                            {
                                var member = byId[0].Members[i++];
                                Require(member.X == 30 + x && member.Y == 30 + y, "exact ore footprint");
                            }
                }
                Main.Map = new WorldMap(128, 128);
                Put(20, 20, 211, 40); Put(21, 20, 211, 1);
                Require(Find("", 947).Length == 0 && Find("Chlorophyte").Length == 0, "no independent dim seed");
                Put(22, 20, 6, 41); Put(23, 20, 6, 1);
                Require(Find("", 11)[0].Members.Length == 2 && Find("Ore")[0].Members.Length == 2, "same ore type only");
                Put(30, 30, 1); Put(31, 30, 1, 40); Put(32, 30, 1);
                Require(Find("", 3).Length == 2, "ordinary stone keeps hover cutoff");
            }
            Main.netMode = 0;
            Main.Map = original;
        }

        private static void CheckSunflower(bool synchronized)
        {
            // One 2x4 plant. Top rows share a flower decoration, while
            // PlaceSunflower can choose a new frame bank for each stem cell.
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 4; dy++)
                {
                    int bank = dy < 2 ? 1 : (dy + dx) % 3;
                    var tile = new Tile { type = 27, frameX = (short)(36 * bank + 18 * dx), frameY = (short)(18 * dy) };
                    tile.active(true);
                    int option = 0;
                    MapHelper.GetTileBaseOption(90 + dx, 76 + dy, 27, tile, ref option);
                    Require(option == (dy < 2 ? 1 : 0), "native sunflower flower/stem option");
                    Main.tile[90 + dx, 76 + dy] = synchronized ? tile : null;
                    Put(90 + dx, 76 + dy, 27, 255, option);
                }
            for (int visible = 8; visible >= 7; visible--)
            {
                if (visible == 7) Put(90, 76, 27, 40, 1);
                var upper = Find("", 63, 90, 70);
                var lower = Find(Lang.GetItemNameValue(63), 0, 90, 85);
                Require(upper.Length == 1 && lower.Length == 1 && upper[0].Same(lower[0]),
                    "one sunflower from either end, frames=" + synchronized);
                foreach (var result in new[] { upper[0], lower[0] })
                {
                    Require(result.Members.Length == visible, "sunflower includes both atlas options");
                    foreach (var cell in result.Members)
                        Require(cell.X >= 90 && cell.X <= 91 && cell.Y >= 76 && cell.Y <= 79 &&
                            (visible == 8 || cell.X != 90 || cell.Y != 76), "sunflower excludes dark corner");
                }
            }
        }

        private static void CheckNpcs()
        {
            // CPU probe has no asset repository. Initialize native profile
            // metadata without requesting textures, then test as a client.
            bool dedicated = Main.dedServ;
            try
            {
                Main.dedServ = true;
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Terraria.GameContent.TownNPCProfiles).TypeHandle);
            }
            finally { Main.dedServ = dedicated; }
            for (int i = 0; i < 3; i++)
            {
                var npc = new NPC { active = true, life = 50, type = i == 2 ? 1 : 18, townNPC = i != 2,
                    GivenName = "Ada", whoAmI = i, Center = new Vector2(16 * (60 + 5 * i), 16 * 50) };
                npc.netID = npc.type;
                Main.npc[i] = npc;
                Put(60 + 5 * i, 50, 1);
            }
            var both = Find("Ada", 0, 60, 50);
            Require(both.Length == 2 && !both[0].Same(both[1]) && Find("Nurse").Length == 2 &&
                Find("Ada", 947).Length == 1, "town head, personal/type names and ID isolation");
            var refresh = (Func<MapSearchTarget, bool>)Delegate.CreateDelegate(typeof(Func<MapSearchTarget, bool>), host.GetMethod("Refresh", Flags));
            Main.npc[0].Center = new Vector2(62 * 16, 50 * 16);
            Put(62, 50, 211, 40);
            Require(refresh(both[0]) && !both[0].Visible, "dark movement hides direction");
            Put(62, 50, 1);
            Require(refresh(both[0]) && both[0].X == 62, "same visible instance follows");
            Main.npc[0] = Main.npc[1];
            Require(!refresh(both[0]), "same-name slot replacement");
            for (int i = 0; i < 16; i++)
            {
                var segment = new NPC { active = true, life = 500, type = i == 0 ? 134 : 135, whoAmI = i,
                    GivenName = "Chain", Center = new Vector2(16 * (60 + i), 16 * 51) };
                segment.netID = segment.type; segment.ai[0] = i + 1; Main.npc[i] = segment;
                Put(60 + i, 51, 1);
            }
            var worm = Find("Chain");
            Require(worm.Length == 1 && worm[0].X == 67 && worm[0].Nearest(60, 51, out _, out _) == 0, "15-segment icon, real center");
            Main.npc[0].active = false;
            Require(!refresh(worm[0]), "despawn");
        }

        private static void Workload()
        {
            Main.netMode = 0;
            Main.maxTilesX = 8400; Main.maxTilesY = 2400; Main.Map = new WorldMap(8400, 2400);
            Measure("miss", 0);
            Put(8380, 2350, 211); Measure("far", 1);
            for (int x = 4100; x < 4300; x++)
                for (int y = 1100; y < 1300; y++) Put(x, y, 211);
            Measure("dense", 3);
        }

        private static void Measure(string scene, int count)
        {
            var method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Flags);
            var allocated = method == null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
            long bytes = allocated?.Invoke() ?? 0;
            var timer = Stopwatch.StartNew();
            var job = Start("", 947, 4200, 1200);
            var scan = (MapSearchScan)host.GetField("scan", Flags).GetValue(job);
            var advance = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), job, host.GetMethod("Advance", Flags));
            long start = timer.ElapsedTicks, peak = 0;
            int frames = 0, total = 0, max = 0;
            bool done;
            do
            {
                long before = timer.ElapsedTicks;
                done = advance();
                peak = Math.Max(peak, timer.ElapsedTicks - before);
                total += scan.Work; max = Math.Max(max, scan.Work);
                Require(++frames < 20000 && max <= 196608 + 496, "bounded native work");
            } while (!done);
            timer.Stop();
            long delta = (allocated?.Invoke() ?? 0) - bytes;
            Require(Results(job).Length == count && (count == 3 ? total < 1000000 : total >= 8380 * 2371), "large search coverage and early exit");
            Console.WriteLine("MAP SEARCH {0} steps={1} work={2} peakWork={3} prepareMs={4:F3} peakStepMs={5:F3} totalCpuWallMs={6:F3} allocation={7}",
                scene, frames, total, max, 1000.0 * start / Stopwatch.Frequency, 1000.0 * peak / Stopwatch.Frequency,
                timer.Elapsed.TotalMilliseconds, allocated == null ? "unknown" : delta.ToString());
        }

        private static void Box(int left, int style)
        {
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                {
                    Put(left + dx, 32 + dy, 21, 255, 1);
                    var tile = new Tile { type = 21, frameX = (short)(style * 36 + dx * 18), frameY = (short)(dy * 18) };
                    tile.active(true); Main.tile[left + dx, 32 + dy] = tile;
                }
        }

        private static void Put(int x, int y, int tile, byte light = 255, int option = 0)
        {
            var m = new MapTile { Type = (ushort)MapHelper.TileToLookup(tile, option), Light = light };
            Main.Map.SetTile(x, y, ref m);
        }

        private static bool Can(int id) => (bool)host.GetMethod("CanFind", Flags).Invoke(null, new object[] { id });
        private static object Start(string text, int id, float x, float y) =>
            host.GetMethod("Start", Flags).Invoke(null, new object[] { text, id, x, y });
        private static MapSearchTarget[] Results(object job) => (MapSearchTarget[])host.GetProperty("Results", Flags).GetValue(job);
        private static MapSearchTarget[] Find(string text, int id = 0, float x = 32, float y = 32)
        {
            object job = Start(text, id, x, y);
            var advance = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), job, host.GetMethod("Advance", Flags));
            while (!advance()) { }
            return Results(job);
        }
        private static void Require(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException("Native map search: " + what);
        }
    }
}
