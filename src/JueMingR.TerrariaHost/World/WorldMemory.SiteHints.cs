using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.World
{
    internal sealed partial class WorldMemory
    {
        internal readonly struct SiteSeed
        {
            internal readonly Point Point;
            internal readonly Rectangle Bounds;
            internal readonly long ObservedAt;
            internal readonly bool Current, HasSample, BiomeHint;
            internal SiteSeed(Point point, Rectangle bounds, long observedAt, bool current, bool sample, bool biomeHint)
            { Point = point; Bounds = bounds; ObservedAt = observedAt; Current = current; HasSample = sample; BiomeHint = biomeHint; }
        }

        internal string SiteCoverage
        {
            get
            {
                if (!Ready || !live.IndexLoaded) return "全图索引准备中，以下只有当前局部现场。";
                return (live.CompleteSource ? "本地已索引 " : "联机已同步并索引 ") + live.KnownCells + "/" +
                    (live.Width * live.Height) + " 格。";
            }
        }

        internal string SiteIndexNotice => Ready && live.IndexLoaded && hooksUnavailable ?
            "自动地形更新不可用，索引只代表上次扫描。" : null;

        private const int SitePageHistory = 2048;
        private const int SiteTerrainHistory = 512;
        private sealed partial class Session
        {
            internal long SitePageSequence, SiteCatalogSequence;
            internal readonly (int Id, int[] Materials)[] ChangedSitePages = new (int, int[])[SitePageHistory];
            internal readonly Dictionary<int, long> SitePageVersions = new Dictionary<int, long>();
            internal int SiteTerrainSequence;
            internal readonly (int Revision, Rectangle Area)[] SiteTerrainChanges =
                new (int, Rectangle)[SiteTerrainHistory];

            internal void PublishSiteTerrain(Rectangle area) =>
                SiteTerrainChanges[SiteTerrainSequence++ % SiteTerrainHistory] = (Revision, area);

            internal void PublishSitePage(int page, int[] materials = null)
            {
                long sequence = ++SitePageSequence;
                ChangedSitePages[(int)(sequence % SitePageHistory)] = (page, materials);
                SitePageVersions[page] = sequence;
            }
        }

        internal long SitePageVersion => live?.SitePageSequence ?? 0;
        internal int SiteTerrainStamp => live?.Revision ?? 0;

        internal bool SiteTerrainChanged(Rectangle area, int since)
        {
            if (!Ready || since >= live.Revision || SiteTerrainRevision(area) <= since) return false;
            int first = Math.Max(0, live.SiteTerrainSequence - SiteTerrainHistory);
            for (int index = live.SiteTerrainSequence - 1; index >= first; index--)
            {
                var entry = live.SiteTerrainChanges[index % SiteTerrainHistory];
                if (entry.Revision <= since) return false;
                if (entry.Area.Intersects(area)) return true;
            }
            return first != 0;
        }

        internal int SiteTerrainRevision(Rectangle rectangle)
        {
            if (!Ready || rectangle.Width <= 0 || rectangle.Height <= 0) return 0;
            var area = Rectangle.Intersect(rectangle, new Rectangle(0, 0, live.Width, live.Height));
            if (area.Width <= 0 || area.Height <= 0) return 0;
            int latest = 0;
            for (int row = area.Top / Side; row <= (area.Bottom - 1) / Side; row++)
                for (int column = area.Left / Side; column <= (area.Right - 1) / Side; column++)
                    latest = Math.Max(latest, Version(live, row * live.Columns + column));
            return latest;
        }

        private static readonly int[] DesertSandInputs =
        {
            TileID.Sand, TileID.Ebonsand, TileID.Pearlsand, TileID.Crimsand,
            TileID.HardenedSand, TileID.CorruptHardenedSand, TileID.HallowHardenedSand, TileID.CrimsonHardenedSand,
            TileID.Sandstone, TileID.CorruptSandstone, TileID.HallowSandstone, TileID.CrimsonSandstone
        };

        internal bool SiteSceneCannotBeDesert(Rectangle scan)
        {
            // A previously scanned page cannot prove absence if native terrain changes are not tracked.
            if (!Ready || !live.IndexLoaded || hooksUnavailable || Main.dualDungeonsSeed) return false;
            var area = Rectangle.Intersect(scan, new Rectangle(0, 0, live.Width, live.Height));
            if (area.Width <= 0 || area.Height <= 0) return false;
            // Every possible native scan fits inside this union. Whole pages
            // may count surplus sand and coastal subtraction only lowers the
            // native count, so only a verified upper bound can retire it.
            int upper = 0, threshold = SceneMetrics.DesertTileThreshold;
            for (int row = area.Top / Side; row <= (area.Bottom - 1) / Side; row++)
                for (int column = area.Left / Side; column <= (area.Right - 1) / Side; column++)
                {
                    int id = row * live.Columns + column;
                    if (!live.VerifiedPages.Contains(id) || !live.Pages.TryGetValue(id, out var page) ||
                        page.Revision != Version(live, id)) return false;
                    foreach (int type in DesertSandInputs)
                        if (page.Counts.TryGetValue(type, out int count)) upper += count;
                    if (upper >= threshold) return false;
                }
            return true;
        }

        // A blocked goal can listen for its own material near its admitted
        // reference without waking on each unrelated index publish.
        internal bool ReadRelevantSiteEvidence(ref long cursor, Point origin, int radius, int liquid, int ore)
        {
            var session = live;
            if (!Ready || session == null || session.SitePageSequence <= cursor) return false;
            cursor = Math.Max(cursor, session.SitePageSequence - SitePageHistory);
            long maximum = radius <= 0 ? Int64.MaxValue : (long)radius * radius;
            int material = ore >= 0 ? ore : LiquidBase + liquid;
            bool related = false;
            for (int budget = 64; budget > 0 && cursor < session.SitePageSequence; budget--)
            {
                var change = session.ChangedSitePages[(int)(++cursor % SitePageHistory)];
                int id = change.Id;
                if (DistanceSquared(NearestInside(origin, Bounds(session, id)), origin) > maximum ||
                    !session.VerifiedPages.Contains(id)) continue;
                related |= ore == TileID.Count ?
                    change.Materials?.Any(key => key >= 0 && key < TileID.Count && TileID.Sets.Ore[key]) == true :
                    liquid < 0 && ore < 0 || change.Materials?.Contains(material) == true;
            }
            return related;
        }

        internal sealed class SiteSearchCursor
        {
            internal IEnumerator<(int Id, int Ring)> Initial;
            internal int InitialRing;
            internal IEnumerator<Place> Catalog;
            internal readonly Dictionary<int, long> ReadVersions = new Dictionary<int, long>();
            internal readonly HashSet<int> Unverified = new HashSet<int>();
            internal readonly Queue<(int Id, long Version, IEnumerator<SitePart> Parts)> PageParts =
                new Queue<(int, long, IEnumerator<SitePart>)>();
            internal long ChangeSequence, CatalogSequence = -1;
            internal bool Started, Scanning, WaitingForIndex;
        }

        internal bool HasSiteSearchWork(SiteSearchCursor cursor) => Ready &&
            (live.IndexLoaded && (!cursor.Started || cursor.Scanning || cursor.PageParts.Count != 0 || cursor.ChangeSequence != live.SitePageSequence) ||
            live.Saved != null && (cursor.Catalog != null || cursor.CatalogSequence != live.SiteCatalogSequence));

        internal bool UnreadSitePagesMayBeCloser(SiteSearchCursor cursor, Point origin, int radius, long candidateDistance)
        {
            if (!Ready || !live.IndexLoaded) return false;
            if (cursor.Catalog != null || cursor.ChangeSequence < live.SitePageSequence) return true;
            if (cursor.PageParts.Any(entry => DistanceSquared(NearestInside(origin, Bounds(live, entry.Id)), origin) <= candidateDistance))
                return true;
            if (cursor.Initial == null) return false;
            if (cursor.InitialRing == 0) return true;
            // Everything inside the preceding full ring has been visited.
            // The partially read ring is not ordered by Euclidean distance;
            // its unread axis pages may be closer than an already seen corner.
            int ring = cursor.InitialRing - 1;
            int column = origin.X / Side, row = origin.Y / Side;
            int left = (column - ring) * Side - 1, right = (column + ring + 1) * Side;
            int top = (row - ring) * Side - 1, bottom = (row + ring + 1) * Side;
            long minimum = Int64.MaxValue;
            if (left >= 0) minimum = Math.Min(minimum, origin.X - left);
            if (right < live.Width) minimum = Math.Min(minimum, right - origin.X);
            if (top >= 0) minimum = Math.Min(minimum, origin.Y - top);
            if (bottom < live.Height) minimum = Math.Min(minimum, bottom - origin.Y);
            return minimum != Int64.MaxValue && (radius == 0 || minimum <= radius) && minimum * minimum <= candidateDistance;
        }

        internal void DemandSitePages(Point center)
        {
            var session = live;
            if (!Ready || session == null) return;
            // Local and registered landmark neighborhoods share the bounded
            // capture queue with the ordinary cold pass.
            foreach (var page in SitePageOrder(session, center, 50).Take(9))
                DemandSitePage(session, page.Id);
        }

        private static void DemandSitePage(Session session, int id)
        {
            if (session.SiteDemand.Count >= 48 || session.SiteDemand.Contains(id) ||
                session.VerifiedPages.Contains(id) && session.Pages.TryGetValue(id, out var existing) &&
                (existing.SiteParts != null || !existing.Counts.Keys.Any(key => key >= LiquidBase ||
                    key >= 0 && key < TileID.Sets.Ore.Length && TileID.Sets.Ore[key]))) return;
            var bounds = Bounds(session, id);
            if (!WorldTileKnowledge.RegionKnown(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)) return;
            session.SiteDemand.Add(id);
            if (session.Capture?.Id != id && !session.InFlightPages.Contains(id) && !session.Batch.Any(read => read.Id == id))
                session.SiteWork.Enqueue(id);
        }

        internal IReadOnlyList<SiteSeed> SiteSeeds(Point origin, int radius, int liquid, string biome, int ore = -1)
            => ReadSiteSeeds(new SiteSearchCursor(), origin, radius, liquid, biome, ore, 192);

        internal IReadOnlyList<SiteSeed> ReadSiteSeeds(SiteSearchCursor cursor, Point origin, int radius, int liquid,
            string biome, int ore, int budget = 64)
        {
            if (!Ready || !live.IndexLoaded)
            {
                cursor.WaitingForIndex = true;
                return Array.Empty<SiteSeed>();
            }
            var session = live;
            long maxDistance = radius == 0 ? Int64.MaxValue : (long)radius * radius;
            int material = ore >= 0 ? ore : LiquidBase + liquid;
            bool anyOre = ore == TileID.Count;
            bool needsMaterial = liquid >= 0 || ore >= 0;
            bool takePublished = true;
            var seeds = new List<SiteSeed>();
            if (!cursor.Started || session.SitePageSequence - cursor.ChangeSequence >= SitePageHistory)
            {
                // If this task was dormant past the finite journal, restart
                // only the cursor. Previously read page versions still suppress
                // work and the task retains its resource and route witnesses.
                cursor.Initial = SitePageOrder(session, origin, radius).GetEnumerator();
                cursor.InitialRing = 0;
                cursor.ChangeSequence = session.SitePageSequence;
                cursor.Started = true;
            }
            for (int parts = 0; parts < 16 && cursor.PageParts.Count != 0; parts++)
            {
                var continuation = cursor.PageParts.Dequeue();
                if (!session.VerifiedPages.Contains(continuation.Id) ||
                    !session.SitePageVersions.TryGetValue(continuation.Id, out long currentVersion) ||
                    currentVersion != continuation.Version || !continuation.Parts.MoveNext())
                {
                    continuation.Parts.Dispose();
                    continue;
                }
                var sample = continuation.Parts.Current;
                var page = session.Pages[continuation.Id];
                var bounds = Bounds(session, continuation.Id);
                AddPart(sample, bounds, page);
                cursor.PageParts.Enqueue(continuation);
            }
            while (budget-- > 0 && NextPageId(out int id))
            {
                var bounds = Bounds(session, id);
                if (DistanceSquared(NearestInside(origin, bounds), origin) > maxDistance) continue;
                bool verified = session.VerifiedPages.Contains(id);
                if (verified) cursor.Unverified.Remove(id); else cursor.Unverified.Add(id);
                if (!session.Pages.TryGetValue(id, out var page)) continue;
                session.SitePageVersions.TryGetValue(id, out long version);
                if (cursor.ReadVersions.TryGetValue(id, out long read) && read == version) continue;
                cursor.ReadVersions[id] = version;
                if (verified && needsMaterial && page.SiteParts != null)
                {
                    if (anyOre || page.SiteParts.ContainsKey(material))
                    {
                        var parts = Parts(page).GetEnumerator();
                        if (parts.MoveNext())
                        {
                            AddPart(parts.Current, bounds, page);
                            cursor.PageParts.Enqueue((id, version, parts));
                        }
                        else parts.Dispose();
                    }
                    continue;
                }
                Point sample = bounds.Center;
                bool hasSample = false;
                if (anyOre)
                {
                    long nearest = maxDistance;
                    foreach (var entry in page.Samples)
                    {
                        if (entry.Key < 0 || entry.Key >= TileID.Count || !TileID.Sets.Ore[entry.Key]) continue;
                        long distance = DistanceSquared(entry.Value, origin);
                        if (distance > nearest || hasSample && distance == nearest &&
                            (entry.Value.Y > sample.Y || entry.Value.Y == sample.Y && entry.Value.X >= sample.X)) continue;
                        sample = entry.Value;
                        nearest = distance;
                        hasSample = true;
                    }
                    if (!hasSample && !page.Counts.Keys.Any(key => key >= 0 && key < TileID.Count && TileID.Sets.Ore[key])) continue;
                }
                else if (needsMaterial)
                {
                    if (!page.Counts.ContainsKey(material)) continue;
                    if (page.Samples.TryGetValue(material, out var observed)) { sample = observed; hasSample = true; }
                }
                if (needsMaterial && page.SiteParts == null) DemandSitePage(session, id);
                // A chunk center is a navigation clue only. Old or unreceived
                // terrain can't donate an active liquid or biome predicate.
                if (DistanceSquared(sample, origin) > maxDistance) { sample = NearestInside(origin, bounds); hasSample = false; }
                seeds.Add(new SiteSeed(sample, bounds, page.ConfirmedUtc, verified, hasSample, IndexSuggestsBiome(page, biome)));
            }
            cursor.Scanning = cursor.Initial != null || cursor.ChangeSequence < session.SitePageSequence || cursor.PageParts.Count != 0;
            cursor.WaitingForIndex = cursor.Unverified.Count != 0;
            return seeds;

            void AddPart(SitePart part, Rectangle bounds, MaterialPage page)
            {
                // The exposed row is already within this verified page. Its
                // closest cell is also the circle/radius lower bound; a left
                // endpoint outside the circle cannot hide a wet cell inside.
                Point sample = part.Width == 0 ? part.First : new Point(
                    Math.Max(part.First.X, Math.Min(part.First.X + part.Width - 1, origin.X)), part.First.Y);
                bool within = DistanceSquared(sample, origin) <= maxDistance;
                seeds.Add(new SiteSeed(within ? sample : NearestInside(origin, bounds), bounds, page.ConfirmedUtc,
                    true, within, IndexSuggestsBiome(page, biome)));
            }

            IEnumerable<SitePart> Parts(MaterialPage page)
            {
                foreach (var entry in page.SiteParts)
                {
                    if (entry.Key != material && (!anyOre || entry.Key < 0 || entry.Key >= TileID.Count || !TileID.Sets.Ore[entry.Key])) continue;
                    foreach (var part in entry.Value) yield return part;
                }
            }

            bool NextPageId(out int id)
            {
                // Keep advancing the spatial lower bound while reading new
                // publishes. A far edit does not hold up a close destination
                // until the rest of the initial world pass has finished.
                if (takePublished && NextPublished(out id))
                {
                    takePublished = false;
                    return true;
                }
                if (cursor.Initial != null)
                {
                    if (cursor.Initial.MoveNext())
                    {
                        (id, cursor.InitialRing) = cursor.Initial.Current;
                        takePublished = true;
                        return true;
                    }
                    cursor.Initial.Dispose();
                    cursor.Initial = null;
                }
                return NextPublished(out id);
            }

            bool NextPublished(out int id)
            {
                if (cursor.ChangeSequence < session.SitePageSequence)
                {
                    id = session.ChangedSitePages[(int)(++cursor.ChangeSequence % SitePageHistory)].Id;
                    return true;
                }
                id = -1;
                return false;
            }
        }

        private static IEnumerable<(int Id, int Ring)> SitePageOrder(Session session, Point origin, int radius)
        {
            int x = origin.X / Side, y = origin.Y / Side;
            int span = Math.Max(Math.Max(x, session.Columns - x - 1), Math.Max(y, session.Rows - y - 1));
            if (radius > 0) span = Math.Min(span, radius / Side + 1);
            yield return (y * session.Columns + x, 0);
            for (int ring = 1; ring <= span; ring++)
            {
                int left = Math.Max(0, x - ring), right = Math.Min(session.Columns - 1, x + ring);
                int top = y - ring, bottom = y + ring;
                for (int col = left; col <= right; col++)
                {
                    if (top >= 0) yield return (top * session.Columns + col, ring);
                    if (bottom < session.Rows) yield return (bottom * session.Columns + col, ring);
                }
                top = Math.Max(0, top + 1);
                bottom = Math.Min(session.Rows - 1, bottom - 1);
                for (int row = top; row <= bottom; row++)
                {
                    if (x - ring >= 0) yield return (row * session.Columns + x - ring, ring);
                    if (x + ring < session.Columns) yield return (row * session.Columns + x + ring, ring);
                }
            }
        }

        private static bool IndexSuggestsBiome(MaterialPage page, string biome)
        {
            // Chunk materials are clues to a biome. Player.SceneMetrics
            // remains the only authority at the companion's actual location.
            switch (biome)
            {
                case "desert": return Sum(TileID.Sand, TileID.Ebonsand, TileID.Pearlsand, TileID.Crimsand, TileID.HardenedSand, TileID.Sandstone) >= 28;
                case "jungle": return Sum(TileID.JungleGrass, TileID.JunglePlants, TileID.JunglePlants2) >= 8;
                case "snow": return Sum(TileID.SnowBlock, TileID.IceBlock, TileID.CorruptIce, TileID.HallowedIce, TileID.FleshIce) >= 28;
                case "mushroom": return Sum(TileID.MushroomGrass, TileID.MushroomPlants) >= 8;
                case "corruption": return Sum(TileID.CorruptGrass, TileID.Ebonstone, TileID.Ebonsand) >= 16;
                case "crimson": return Sum(TileID.CrimsonGrass, TileID.Crimstone, TileID.Crimsand) >= 16;
                case "hallow": return Sum(TileID.HallowedGrass, TileID.Pearlstone, TileID.Pearlsand) >= 16;
                case "temple": return page.Temple.HasValue;
                case "shimmer": return page.Counts.ContainsKey(LiquidBase + 3);
                case null: return true;
                default: return false;
            }
            int Sum(params int[] keys) => keys.Sum(key => page.Counts.TryGetValue(key, out int count) ? count : 0);
        }
    }
}
