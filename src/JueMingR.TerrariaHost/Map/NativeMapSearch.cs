using System;
using System.Collections.Generic;
using System.Diagnostics;
using JueMingR.Features.Exploration;
using JueMingR.TerrariaHost.World;
using Terraria;
using Terraria.ID;
using Terraria.Map;

namespace JueMingR.TerrariaHost.Map
{
    // Game-thread job. The map session drops the whole job on a resubmit,
    // cancel or identity change. No terrain request, background reader or
    // dependency on the exploration counter's historical state.
    internal sealed partial class NativeMapSearch : IMapSearchSource
    {
        private struct Entry
        {
            internal int Tile, Known;
            internal string Legend;
            internal bool Possible, Direct;
        }

        private readonly WorldMap map;
        private readonly int epoch, width, height, itemId;
        private readonly string text;
        private readonly Entry[] entries;
        private readonly HashSet<int> objectCells = new HashSet<int>();
        private MapSearchScan scan;
        private static int[] indexedOptions;
        private static bool[] available;

        internal MapSearchTarget[] Results { get; private set; }
        internal bool Current => ReferenceEquals(Main.Map, map) && epoch == ExplorationMapHooks.Epoch &&
            !ExplorationMapHooks.Loading && width == Main.maxTilesX && height == Main.maxTilesY;

        // Browser layout may ask every frame. Numeric capability is independent
        // of locale, query, synchronization and world. Rebuild on atlas swap.
        internal static bool CanFind(int itemId)
        {
            var counts = MapHelper.tileOptionCounts;
            if (itemId <= 0 || itemId >= ItemID.Count || counts == null) return false;
            if (!ReferenceEquals(counts, indexedOptions))
            {
                var ids = new bool[ItemID.Count];
                for (int t = 0; t < counts.Length; t++)
                {
                    if (counts[t] <= 0) continue;
                    for (int o = 0; o < counts[t]; o++) Add(ids, MapSearchDrops.Known(t, o));
                    var styles = MapSearchDrops.Styles(t);
                    if (styles != null) foreach (int id in styles) Add(ids, id);
                }
                available = ids; indexedOptions = counts;
            }
            return available[itemId];
        }

        private static void Add(bool[] ids, int id) { if (id > 0 && id < ids.Length) ids[id] = true; }

        internal static NativeMapSearch Start(string text, int itemId, float playerX, float playerY)
        {
            var map = Main.Map;
            if (map == null || ExplorationMapHooks.Loading || Main.maxTilesX <= 20 || Main.maxTilesY <= 29 ||
                Main.maxTilesX > map.MaxWidth || Main.maxTilesY > map.MaxHeight ||
                MapHelper.tileLookup == null || MapHelper.tileOptionCounts == null ||
                (itemId == 0 ? string.IsNullOrWhiteSpace(text) : !CanFind(itemId))) return null;
            var job = new NativeMapSearch(map, text?.Trim(), itemId, playerX, playerY);
            return job.Current ? job : null;
        }

        private NativeMapSearch(WorldMap map, string text, int itemId, float x, float y)
        {
            this.map = map; this.text = text; this.itemId = itemId;
            epoch = ExplorationMapHooks.Epoch; width = Main.maxTilesX; height = Main.maxTilesY;
            entries = new Entry[MapHelper.LookupCount()];
            for (int tile = 0; tile < Math.Min(MapHelper.tileOptionCounts.Length, MapHelper.tileLookup.Length); tile++)
            {
                if (MapHelper.tileLookup[tile] == 0) continue;
                bool dynamic = itemId == 0 && Container(tile);
                var styles = MapSearchDrops.Styles(tile);
                if (!dynamic && styles != null)
                    foreach (int id in styles) if (Matches(id)) { dynamic = true; break; }
                for (int option = 0; option < MapHelper.tileOptionCounts[tile]; option++)
                {
                    int lookup = MapHelper.tileLookup[tile] + option;
                    if (lookup >= entries.Length) break;
                    string legend = Lang.GetMapObjectName(lookup);
                    int known = MapSearchDrops.Known(tile, option);
                    bool direct = Contains(legend) || Matches(known);
                    entries[lookup] = new Entry { Tile = tile, Known = known, Legend = legend,
                        Possible = direct || dynamic, Direct = direct };
                }
            }
            scan = new MapSearchScan(this, 10, 10, width - 10, height - 19, x, y);
        }

        private bool Contains(string value) => itemId == 0 && !string.IsNullOrEmpty(value) &&
            value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        private bool Matches(int id) => id > 0 && (itemId != 0 ? itemId == id : Contains(Lang.GetItemNameValue(id)));

        internal bool Advance()
        {
            if (scan == null || !Current) return true;
            if (!scan.Advance(196608, Stopwatch.GetTimestamp() + Stopwatch.Frequency / 500)) return false;
            if (itemId == 0) MergeNpcs();
            if (Current) Results = scan.Results();
            scan = null;
            return true;
        }

        // Called only within the world bounds above. The numeric inner loop
        // skips dark cells and all wall/background lookups before live reads.
        public int Candidate(int x, int y)
        {
            var cell = map[x, y];
            return cell.Light > 40 && cell.Type < entries.Length && entries[cell.Type].Possible ? cell.Type : 0;
        }

        public bool SameResource(int x, int y, int resource)
        {
            // Only a hoverable seed starts a group. Within its four-way walk
            // a known ore can continue through dim, explored map memory.
            // Never consult a live tile to infer a missing map cell.
            var cell = map[x, y];
            if (cell.Light == 0 || cell.Type == 0 || cell.Type >= entries.Length) return false;
            var entry = entries[cell.Type];
            return entry.Tile == resource && entry.Direct && (cell.Light > 40 ||
                entry.Known > 0 && resource < TileID.Sets.Ore.Length && TileID.Sets.Ore[resource]);
        }

        private bool IsMember(int x, int y, int lookup)
        {
            if (x < 10 || y < 10 || x >= width - 10 || y >= height - 19) return false;
            var cell = map[x, y];
            if (cell.Light <= 40) return false;
            // GetTileBaseOption colors the two flower rows and the two
            // stem rows differently. Both belong to one sunflower, even
            // without live frames. Other options can encode distinct styles.
            return cell.Type == lookup || entries[lookup].Tile == TileID.Sunflower &&
                cell.Type < entries.Length && entries[cell.Type].Tile == TileID.Sunflower;
        }

        private static bool Container(int tile) => tile == 21 || tile == 467 || tile == 441 || tile == 468 || tile == 88;

        // Resolve only admitted, still-visible seeds. A missing frame on the
        // client leaves legend and unambiguous mining evidence intact.
        public MapSearchTarget Resolve(int x, int y, int lookup, out int resource, out string name)
        {
            resource = -1; name = null;
            if (!IsMember(x, y, lookup)) return null;
            var entry = entries[lookup];
            int type = entry.Tile;
            int w = MapSearchDrops.Width(type), h = MapSearchDrops.Height(type);
            int product = entry.Known;
            name = product > 0 ? Lang.GetItemNameValue(product) : entry.Legend;
            if (w == 1 && h == 1 && MapSearchDrops.Styles(type) == null &&
                (type >= Main.tileFrameImportant.Length || !Main.tileFrameImportant[type]))
            {
                resource = type;
                return null;
            }
            Tile live = WorldTileKnowledge.CellKnown(x, y) ? Main.tile[x, y] : null;
            bool known = live != null && live.active() && live.type == type && live.frameX >= 0 && (live.frameY >= 0 || type == 314);
            int style = -1, ox = x, oy = y;
            string chest = null;
            if (known)
            {
                style = MapSearchDrops.Style(type, live.frameX, live.frameY);
                // Christmas tree decorations occupy the origin's frame.
                // Other cells of this one family store offsets in tiles.
                if (type == 171)
                {
                    if (live.frameX < w && live.frameY < h) { ox -= live.frameX; oy -= live.frameY; }
                    style = 0;
                }
                else
                {
                    ox -= live.frameX / 18 % w;
                    int periodY = type == 15 || type == 216 || type == 338 || type == 390 || type == 493 || type == 497
                        ? 40 : type == 172 ? 38 : h * 18;
                    oy -= live.frameY % periodY / 18;
                }
                if (MapSearchDrops.Styles(type) != null) product = MapSearchDrops.At(type, style);
                if (Container(type))
                {
                    // These five native branches depend only on frameX.
                    // Do not attach a different live chest's name to stale
                    // map memory (or treat its generic atlas entry as a style).
                    int option = 0;
                    MapHelper.GetTileBaseOption(x, y, type, live, ref option);
                    if (MapHelper.tileLookup[type] + option != lookup) return null;
                    chest = ChestName(type, style, ox, oy, lookup);
                    if (!Matches(product) && !Contains(chest)) return null;
                }
            }
            if (!entry.Direct && !Matches(product) && !Contains(chest)) return null;
            if (!string.IsNullOrEmpty(chest)) name = chest;
            else if (product > 0) name = Lang.GetItemNameValue(product);
            if (string.IsNullOrEmpty(name)) name = entry.Legend;
            if (string.IsNullOrEmpty(name)) return null;
            if (!known && w * h > 1)
            {
                // Consider every legal offset within a single footprint. A
                // missing corner can obscure the left/top run from this seed.
                // Break ties in coordinate order and never reuse another
                // result's cells in ambiguous touching remote objects.
                int best = 0;
                for (int a = x - w + 1; a <= x; a++)
                    for (int b = y - h + 1; b <= y; b++)
                    {
                        int score = 0;
                        for (int i = a; i < a + w; i++)
                            for (int j = b; j < b + h; j++)
                                if (IsMember(i, j, lookup) && !objectCells.Contains((i << 16) | j)) score++;
                        if (score > best) { best = score; ox = a; oy = b; }
                    }
            }
            var members = new MapSearchCell[w * h];
            int used = 0;
            for (int i = ox; i < ox + w; i++)
                for (int j = oy; j < oy + h; j++)
                    if (IsMember(i, j, lookup) && objectCells.Add((i << 16) | j)) members[used++] = new MapSearchCell(i, j);
            if (used == 0) return null;
            if (used < members.Length) Array.Resize(ref members, used);
            return new MapSearchTarget(name, type, members, known ? (ox << 16) | oy : -1, style);
        }

        private string ChestName(int type, int style, int x, int y, int lookup)
        {
            var names = type == 88 ? Lang.dresserType : type == 467 || type == 468 ? Lang.chestType2 : Lang.chestType;
            if (style < 0 || style >= names.Length) return null;
            string name = names[style]?.Value;
            if (type == 441 || type == 468 || itemId != 0 || !IsMember(x, y, lookup) || !WorldTileKnowledge.CellKnown(x, y)) return name;
            int index = Chest.FindChest(x, y);
            var chest = index >= 0 && Main.chest != null && index < Main.chest.Length ? Main.chest[index] : null;
            return chest != null && chest.x == x && chest.y == y && !string.IsNullOrEmpty(chest.name)
                ? name + ": " + chest.name : name;
        }
    }
}
