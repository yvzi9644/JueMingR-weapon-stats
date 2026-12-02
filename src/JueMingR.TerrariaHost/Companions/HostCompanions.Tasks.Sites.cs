using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private const string SiteIndexTimeLabel = "，索引时间 ";
        private const string SiteReferenceSeparator = " · ";
        private static readonly int AnySiteOre = TileID.Count;

        internal readonly struct SiteSpec
        {
            internal readonly string Biome, Purpose, Around, Reference;
            internal readonly int Liquid, Radius, Ore;
            internal bool NeedsResource => Liquid >= 0 || Ore >= 0;
            internal readonly Point Center;
            internal SiteSpec(string biome, string purpose, string around, string reference, int liquid, int radius, Point center, int ore)
            { Biome = biome; Purpose = purpose; Around = around; Reference = reference; Liquid = liquid; Radius = radius; Center = center; Ore = ore; }

            // The authorized location is the actual wet entry (or resource
            // tile). A dry stance may sit outside it to reach that entry.
            internal bool Includes(Point point) => Radius == 0 || SiteDistance(Center, point) <= (long)Radius * Radius;

            internal Rectangle ClipWetRow(Rectangle row)
            {
                if (Radius == 0 || row.Width == 0) return row;
                long dy = row.Y - Center.Y;
                long horizontal = (long)Radius * Radius - dy * dy;
                if (horizontal < 0) return Rectangle.Empty;
                int reach = (int)Math.Sqrt(horizontal);
                return Rectangle.Intersect(row, new Rectangle(Center.X - reach, row.Y, 2 * reach + 1, 1));
            }
        }

        private sealed class SiteCandidate
        {
            internal Point Point;
            internal Rectangle? ProbeBounds;
            internal Point? Footing;
            internal bool Surface, Clue, BiomeClue;
            internal bool ComparedReferenceBank;
            internal long ObservedAt;
            internal long? ProvenCastDistance;
            internal long? MeasuredFishingLower;
            internal CompanionFishingWater.Pond MeasuredFishingPond;
            internal Rectangle? LowerTerrain;
            internal int LowerRevision;
            internal Rectangle? BankTerrain;
            internal int BankRevision;
            internal FishingBankKnowledge Banks;
            internal string Name, Evidence;
            internal string Memory;

            internal SiteCandidate ForTask() => (SiteCandidate)MemberwiseClone();
        }

        private sealed class SiteWitness
        {
            internal SiteSpec Spec;
            internal SiteCandidate Candidate;
            internal SiteCandidate[] QueryOptions;
            internal Actor Actor;
            internal long World, Generation, MemoryEpoch;
            internal bool FixedOption;
        }

        private readonly Dictionary<Guid, SiteWitness> siteWitnesses = new Dictionary<Guid, SiteWitness>();
        private readonly Queue<Guid> siteWitnessOrder = new Queue<Guid>();
        private readonly Dictionary<Guid, SiteQuery> siteQueries = new Dictionary<Guid, SiteQuery>();
        private readonly Queue<Guid> siteQueryOrder = new Queue<Guid>();

        private sealed class SiteQuery
        {
            internal Actor Actor;
            internal long World, MemoryEpoch;
            internal SiteSpec Spec;
            internal readonly WorldMemory.SiteSearchCursor Cursor = new WorldMemory.SiteSearchCursor();
            internal SiteCandidate[] Results = Array.Empty<SiteCandidate>();
        }

        private void RegisterSiteTaskOperations()
        {
            var fields = new[]
            {
                new TaskField("biome", max: 24), new TaskField("liquid", max: 16), new TaskField("purpose", max: 12),
                new TaskField("relative_to", max: 16), new TaskField("reference", max: 100),
                new TaskField("radius", "integer", min: 0, max: 8400), new TaskField("ore_type", "integer", min: 0, max: AnySiteOre)
            };
            RegisterTaskObservation("query_sites", "Find actual liquid and site evidence in known terrain, with coverage and distances. " +
                "relative_to is companion, here, selected or reference. A pylon is an area clue. " +
                "Pass the returned cursor to continue reading the same reference and criteria without moving the companion.",
                QueryTaskSites, fields.Concat(new[] { new TaskField("limit", "integer", min: 1, max: 8),
                    new TaskField("cursor", max: 40) }).ToArray());
            RegisterTravelTaskOperation("investigate_site", "Investigate a described site using game-side scouting and optional arrival, waiting or fishing. " +
                "With finish=observe, read evidence without travelling.",
                TaskInvestigateSite, CancelSiteTask, fields.Concat(new[] { new TaskField("site", max: 64),
                    new TaskField("finish", "string", true, 1, 10, "arrive", "stay", "fish", "observe", "survey"),
                    new TaskField("quantity", "integer", min: 0, max: 100),
                    new TaskField("item_type","integer", false, 1, ItemID.Count - 1),
                    new TaskField("notify_no_bait","boolean"), new TaskField("finish_if_blocked","boolean"), new TaskField("finish_when", "string", false, 1, 9, "bait", "inventory", "either") }).ToArray());
        }

        private bool TrySiteSpec(Actor actor, FishingAnchor anchor, string biome, string liquid, string purpose, string relative,
            string reference, int radius, out SiteSpec spec, int ore = -1)
        {
            spec = default;
            string area = NormalizeSiteBiome(biome);
            int water = NormalizeSiteLiquid(liquid);
            string around = String.IsNullOrWhiteSpace(relative) ? "companion" : relative;
            purpose = String.IsNullOrWhiteSpace(purpose) ? "observe" : purpose;
            if (area == "unknown" || water == -2 || radius < 0 || radius > 8400 || ore > AnySiteOre ||
                ore >= 0 && (water >= 0 || purpose == "fish" || ore != AnySiteOre && !TileID.Sets.Ore[ore]) ||
                purpose != "observe" && purpose != "stand" && purpose != "fish") return false;
            if (purpose == "fish" && water < 0) water = 0;
            if (purpose == "fish" && water == 3) return false;
            Point center;
            if (around == "companion" && anchor.CompanionPoint is Point origin)
                center = origin;
            else if (around == "companion" || around == "here" || around == "selected")
            {
                if (!TryWorldMaterialOrigin(actor, anchor, around, out center, out _)) return false;
            }
            else if (around != "reference" || !TrySiteCenterReference(actor, anchor, reference, out center)) return false;
            if (around == "reference" && anchor.WorkReference == reference && anchor.WorkPoint is Point expected && center != expected)
                return false;
            spec = new SiteSpec(area, purpose, around, reference, water, radius, center, ore);
            return true;
        }

        private bool TrySiteCenterReference(Actor actor, FishingAnchor anchor, string reference, out Point center)
        {
            if (TryWorldMaterialOrigin(actor, anchor, reference ?? "", out center, out _) && !String.IsNullOrEmpty(reference)) return true;
            if (reference?.StartsWith("pylon:", StringComparison.Ordinal) != true || Main.PylonSystem?.Pylons == null) return false;
            foreach (var pylon in Main.PylonSystem.Pylons)
                if (PylonTaskReference(pylon) == reference)
                { center = new Point(pylon.PositionInTiles.X, pylon.PositionInTiles.Y); return true; }
            return false;
        }

        private static readonly (string Key, string Label, Func<Player, bool> Matches, string Alias)[] SiteBiomes =
        {
            ("desert", "沙漠", body => body.ZoneDesert || body.ZoneUndergroundDesert, "绿洲"),
            ("snow", "雪原", body => body.ZoneSnow, "雪地"),
            ("jungle", "丛林", body => body.ZoneJungle, null),
            ("ocean", "海岸", body => body.ZoneBeach, "beach|海洋|海边"),
            ("mushroom", "发光蘑菇群系", body => body.ZoneGlowshroom, "glowingmushroom|蘑菇|发光蘑菇"),
            ("hallow", "神圣", body => body.ZoneHallow, null),
            ("corruption", "腐化", body => body.ZoneCorrupt, null),
            ("crimson", "猩红", body => body.ZoneCrimson, null),
            ("dungeon", "地牢", body => body.ZoneDungeon, null),
            ("temple", "神庙", body => body.ZoneLihzhardTemple, null),
            ("forest", "森林", body => body.ZoneOverworldHeight && !body.ZoneDesert && !body.ZoneSnow && !body.ZoneJungle &&
                !body.ZoneBeach && !body.ZoneGlowshroom && !body.ZoneHallow && !body.ZoneCorrupt && !body.ZoneCrimson, "surfacepurity"),
            ("underground", "地下", body => body.ZoneDirtLayerHeight || body.ZoneRockLayerHeight, null),
            ("cavern", "洞穴", body => body.ZoneRockLayerHeight, null),
            ("shimmer", "微光", body => body.ZoneShimmer, "以太")
        };

        private static string NormalizeSiteBiome(string value)
        {
            if (String.IsNullOrWhiteSpace(value) || String.Equals(value, "any", StringComparison.OrdinalIgnoreCase)) return null;
            value = value.Trim().ToLowerInvariant();
            foreach (var biome in SiteBiomes)
                if (biome.Key == value || biome.Label == value || biome.Alias?.Split('|').Contains(value, StringComparer.Ordinal) == true)
                    return biome.Key;
            return "unknown";
        }

        private static int NormalizeSiteLiquid(string value)
        {
            switch (value?.Trim().ToLowerInvariant())
            {
                case null: case "": case "any": return -1;
                case "water": case "水": case "普通水": case "水池": return 0;
                case "lava": case "熔岩": case "岩浆": return 1;
                case "honey": case "蜂蜜": return 2;
                case "shimmer": case "微光": return 3;
                default: return -2;
            }
        }

        private static string SiteLiquidName(int kind) =>
            kind == 0 ? "普通水面" : kind == 1 ? "熔岩" : kind == 2 ? "蜂蜜" : kind == 3 ? "微光液体" : "地形";
        private static string SiteBiomeName(string key) => SiteBiomes.FirstOrDefault(row => row.Key == key).Label ?? "";
        private static bool OriginalSiteBiome(Player body, string biome) =>
            biome == null || SiteBiomes.FirstOrDefault(row => row.Key == biome).Matches?.Invoke(body) == true;

        private CompanionTaskOutcome QueryTaskSites(TaskExecution execution)
        {
            string continuation = execution.Text("cursor");
            int limit = execution.Number("limit", 4);
            if (continuation != null)
            {
                if (!Guid.TryParseExact(continuation, "N", out var id) || !siteQueries.TryGetValue(id, out var retained) ||
                    !ReferenceEquals(retained.Actor, execution.Actor) || retained.World != session ||
                    retained.MemoryEpoch != (SharedWorldMemory?.Epoch ?? 0))
                    return TaskOutcome("failed", "这次地点查询已经失效，请重新查询。");
                return QuerySiteEvidence(execution.Actor, retained.Spec, limit, retained, continuation, execution.CaptureObservationEvidence);
            }
            if (!TrySiteSpec(execution.Actor, execution.Anchor, execution.Text("biome"), execution.Text("liquid"), execution.Text("purpose"),
                execution.Text("relative_to"), execution.Text("reference"), execution.Number("radius"), out var spec, execution.Number("ore_type", -1)))
                return TaskOutcome("failed", "地点条件或参照点当前不可核实。");
            long memoryEpoch = SharedWorldMemory?.Epoch ?? 0;
            foreach (var current in siteQueries)
            {
                var matched = current.Value;
                if (ReferenceEquals(matched.Actor, execution.Actor) && matched.World == session &&
                    matched.MemoryEpoch == memoryEpoch && matched.Spec.Equals(spec))
                    return QuerySiteEvidence(execution.Actor, spec, limit, matched, current.Key.ToString("N"), execution.CaptureObservationEvidence);
            }
            var key = Guid.NewGuid();
            var query = new SiteQuery { Actor = execution.Actor, Spec = spec, World = session, MemoryEpoch = memoryEpoch };
            siteQueries.Add(key, query);
            siteQueryOrder.Enqueue(key);
            if (siteQueryOrder.Count > 24) siteQueries.Remove(siteQueryOrder.Dequeue());
            return QuerySiteEvidence(execution.Actor, spec, limit, query, key.ToString("N"), execution.CaptureObservationEvidence);
        }

        private void RetireSiteQueries(Actor actor)
        {
            if (actor == null)
            {
                siteQueries.Clear();
                siteQueryOrder.Clear();
                return;
            }
            foreach (var result in siteQueries.Where(entry => ReferenceEquals(entry.Value.Actor, actor)).ToArray())
                siteQueries.Remove(result.Key);
        }

        private CompanionTaskOutcome QuerySiteEvidence(Actor actor, SiteSpec spec, int limit, SiteQuery query = null,
            string continuation = null, bool captureEvidence = false)
        {
            var observed = ReadSiteCandidates(actor, spec, query?.Cursor, pageBudget: 192);
            if (query != null)
            {
                // The confirmed biome-only row describes the actor's current stance.
                // Only this read may publish it; a prior cursor keeps evidence, not a current body observation.
                query.Results = RankSiteCandidates(observed.Concat(query.Results.Where(site => site.Clue || spec.NeedsResource &&
                    ActualSiteResource(site.Point, spec, spec.Purpose == "fish"))).GroupBy(site => site.Point)
                    .Select(group => group.First()), spec).Take(24).ToArray();
                observed = query.Results;
            }
            var candidates = new List<SiteCandidate>(limit);
            foreach (var candidate in observed)
            {
                if (candidates.Any(prior => SiteDistance(prior.Point, candidate.Point) < 5 * 5 && prior.Clue == candidate.Clue)) continue;
                candidates.Add(candidate);
                if (candidates.Count == limit) break;
            }
            string origin = spec.Around == "companion" ? "队友" : spec.Around == "here" ? "发话时玩家位置" : "指定参照点";
            string first = "以" + origin + "为参照（图格 " + spec.Center.X + "，" + spec.Center.Y + "），当前已知范围内" +
                (candidates.Count == 0 ? "还没有核实到符合条件的地点。" :
                    candidates[0].Surface ? (spec.Ore >= 0 ? "已见到矿物，落脚和行动条件待现场复核。" : "已见到液体，落脚和行动条件待现场复核。") :
                    "有可调查的地点线索，尚未核实行动条件。");
            // The compact reply also keeps the index warning without including search cursors.
            if (SharedWorldMemory?.SiteIndexNotice is string indexNotice) first += " " + indexNotice;
            string details = SharedWorldMemory?.SiteCoverage ?? "只读取当前已经知道的地形。";
            bool pending = query != null && (query.Cursor.WaitingForIndex || SharedWorldMemory?.HasSiteSearchWork(query.Cursor) == true);
            if (pending)
                details += " 还有范围待查，可用 cursor=" + continuation + " 继续按原条件查看。";
            var rows = new List<string>();
            string firstReference = null;
            foreach (var candidate in candidates)
            {
                string reference = RememberSite(actor, spec, candidate);
                if (firstReference == null) firstReference = reference;
                rows.Add(candidate.Name + (candidate.Clue ? "的区域参考图格 (" : "的已观察图格 (") + candidate.Point.X + "," + candidate.Point.Y + ") 距" + origin + "约 " +
                    (int)Math.Sqrt(SiteDistance(spec.Center, candidate.Point)) + " 格，" + candidate.Evidence +
                    (candidate.ObservedAt == 0 ? "" : SiteIndexTimeLabel + new DateTime(candidate.ObservedAt, DateTimeKind.Utc).ToString("u")) +
                    SiteReferenceSeparator + reference);
            }
            if (TryResolveSite(firstReference, actor, out var primary)) primary.QueryOptions = candidates.ToArray();
            return TaskOutcome("succeeded", first + "\n" + details + (rows.Count == 0 ? "" : "\n" + String.Join("\n", rows)),
                candidates.Count, firstReference, observationEvidence: captureEvidence ? ObservationEvidence(spec.Biome, spec.Purpose, spec.Center.X, spec.Center.Y,
                    spec.Liquid, spec.Radius, spec.Ore, pending, candidates.OrderBy(candidate => candidate.Point.X).ThenBy(candidate => candidate.Point.Y)
                        .Select(candidate => (object)ObservationEvidence(candidate.Point.X, candidate.Point.Y, candidate.Surface,
                            candidate.Clue, candidate.BiomeClue, candidate.Evidence)).ToArray()) : null);
        }

        private static string SiteChatSummary(CompanionTaskOutcome outcome, bool locations = false)
        {
            if (outcome == null) return "尚未获得可用的地点证据。";
            var lines = outcome.Detail.Split('\n');
            if (!locations || lines.Length <= 2) return lines[0];
            return lines[0] + "\n" + String.Join("\n", lines.Skip(2).Take(2).Select(line =>
            {
                int cut = line.IndexOf(SiteIndexTimeLabel, StringComparison.Ordinal);
                if (cut < 0) cut = line.IndexOf(SiteReferenceSeparator, StringComparison.Ordinal);
                return (cut < 0 ? line : line.Substring(0, cut)).TrimEnd('。') + "。";
            }));
        }

        private static bool SiteEvidenceUnchanged(CompanionTaskOutcome previous, CompanionTaskOutcome current)
        {
            if (previous?.ObservationEvidence != null && current?.ObservationEvidence != null)
                return previous.State == current.State && previous.ObservationEvidence == current.ObservationEvidence;
            if (previous == null || current == null || previous.State != current.State || previous.Completed != current.Completed ||
                previous.Value != current.Value) return false;
            return previous.Detail == current.Detail || previous.Value?.StartsWith("site:", StringComparison.Ordinal) == true &&
                StableRows(previous.Detail) == StableRows(current.Detail);

            // A re-index time alone cannot buy another model round. Compare
            // the coverage, candidate coordinates, proof classes and refs.
            string StableRows(string detail) => String.Join("\n", detail.Split('\n').Select(line =>
            {
                int time = line.IndexOf(SiteIndexTimeLabel, StringComparison.Ordinal);
                int reference = time < 0 ? -1 : line.IndexOf(SiteReferenceSeparator, time, StringComparison.Ordinal);
                return reference < 0 ? line : line.Remove(time, reference - time);
            }));
        }

        private IReadOnlyList<SiteCandidate> ReadSiteCandidates(Actor actor, SiteSpec spec,
            WorldMemory.SiteSearchCursor cursor = null, bool local = true, int pageBudget = 64)
        {
            var results = new Dictionary<Point, SiteCandidate>();
            Point actual = CompanionNativeContact.Feet(actor.Body).ToTileCoordinates();
            if (local && spec.NeedsResource)
            {
                // This bounded local read also serves first entry, before
                // the shared index has published any pages.
                for (int y = spec.Center.Y - 8; y <= spec.Center.Y + 8; y++)
                    for (int x = spec.Center.X - 8; x <= spec.Center.X + 8; x++)
                    {
                        var point = new Point(x, y);
                        if (ActualSiteResource(point, spec, spec.Purpose == "fish"))
                            Add(point, true, false, WithinKnownBiome(point), spec.Ore >= 0 ? "当前已知地形实际有矿物，落脚待核实" :
                                "当前已知地形实际有液体，池界和落脚待核实");
                    }
            }
            else if (local && OriginalSiteBiome(actor.Body, spec.Biome))
                Add(actual, false, false, true, "队友刚站在这里，原版角色群系已确认");

            if (SharedWorldMemory != null)
            {
                if (cursor != null && local) SharedWorldMemory.DemandSitePages(spec.Center);
                if (spec.NeedsResource)
                {
                    var saved = cursor == null ? SharedWorldMemory.FindPlaces(null, spec.Liquid == 3 ? "shimmer" :
                        spec.Ore >= 0 ? "ore" : "place", spec.Center, 16).AsEnumerable() : SharedWorldMemory.ReadSiteCatalog(cursor);
                    foreach (var place in saved)
                        if (place.Revision > 0 && !place.Reported && !place.Invalid &&
                            (spec.Liquid == 3 && place.Category == "shimmer" ||
                            spec.Liquid >= 0 && spec.Liquid <= 2 && place.Category == "place" && ActualSiteResource(place.Point, spec, false) ||
                            spec.Ore >= 0 && place.OreTileType >= 0 && (spec.Ore == AnySiteOre || place.OreTileType == spec.Ore)))
                        {
                            bool verified = !place.Invalid && ActualSiteResource(place.Point, spec, false);
                            Add(place.Point, verified, !verified, WithinKnownBiome(place.Point), verified ? "共享世界记录，当前可见图格与现场观察一致" :
                                "共享世界记录，仍需到场复核", place.ConfirmedUtc, place.ShimmerPool?.Bounds, place.Reference, place.Footing);
                        }
                }
                var seeds = cursor == null ? SharedWorldMemory.SiteSeeds(spec.Center, spec.Radius, spec.Liquid, spec.Biome, spec.Ore) :
                    SharedWorldMemory.ReadSiteSeeds(cursor, spec.Center, spec.Radius, spec.Liquid, spec.Biome, spec.Ore, pageBudget);
                foreach (var seed in seeds)
                {
                    bool wet = seed.Current && seed.HasSample && spec.NeedsResource &&
                        ActualSiteResource(seed.Point, spec, spec.Purpose == "fish");
                    Add(seed.Point, wet, !wet, seed.BiomeHint || WithinKnownBiome(seed.Point),
                        wet ? (spec.Ore >= 0 ? "索引与当前地形确认矿物，仍需到场" : "索引与当前地形确认液体，仍需到场") :
                            seed.Current ? "当前区域索引线索，需核实实际地点" : "历史索引线索，当前地形未核实",
                        seed.ObservedAt, seed.Bounds);
                }
            }
            string pylonBiome = spec.Biome ?? (spec.Liquid == 3 ? "shimmer" : null);
            if (local && pylonBiome != null && Main.PylonSystem?.Pylons != null)
                foreach (var pylon in Main.PylonSystem.Pylons)
                    if (NormalizeSiteBiome(pylon.TypeOfPylon.ToString()) == pylonBiome)
                    {
                        var point = new Point(pylon.PositionInTiles.X, pylon.PositionInTiles.Y);
                        if (cursor != null && (spec.Radius == 0 || SiteDistance(spec.Center, point) <= (long)spec.Radius * spec.Radius))
                            SharedWorldMemory?.DemandSitePages(point);
                        Add(point, false, true, true,
                            SiteBiomeName(pylonBiome) + "晶塔只能提示调查区域，未确认液体、落脚或可传送");
                    }

            var unique = new List<SiteCandidate>();
            foreach (var next in RankSiteCandidates(results.Values, spec))
            {
                // Keep separate witnesses for execution. A measured pond or
                // shared archival identity can prove they are the same place.
                if (cursor != null || !unique.Any(prior => SiteDistance(prior.Point, next.Point) < 5 * 5 && prior.Clue == next.Clue))
                    unique.Add(next);
                if (cursor == null && unique.Count == 12) break;
            }
            return unique;

            bool WithinKnownBiome(Point point) => spec.Biome == null || SiteDistance(point, actual) <= 12 * 12 && OriginalSiteBiome(actor.Body, spec.Biome);
            void Add(Point point, bool surface, bool clue, bool biome, string evidence, long time = 0, Rectangle? bounds = null,
                string memory = null, Point? footing = null)
            {
                if (!WorldGen.InWorld(point.X, point.Y, 4) || !spec.Includes(point))
                    return;
                if (results.TryGetValue(point, out var existing) && (!existing.Clue || clue && existing.BiomeClue))
                {
                    if (memory != null) existing.Memory = memory;
                    if (footing.HasValue) existing.Footing = footing;
                    if (!existing.ProbeBounds.HasValue && bounds.HasValue) existing.ProbeBounds = bounds;
                    return;
                }
                results[point] = new SiteCandidate { Point = point, Surface = surface, Clue = clue, BiomeClue = biome, Evidence = evidence,
                    Name = SiteBiomeName(spec.Biome) + (surface ? spec.Ore >= 0 ? "矿点" : SiteLiquidName(spec.Liquid) : "调查区域"), ObservedAt = time,
                    ProbeBounds = bounds, Memory = memory ?? existing?.Memory, Footing = footing ?? existing?.Footing };
            }
        }

        private static long SiteRank(SiteSpec spec, SiteCandidate site) => site.ProvenCastDistance ?? SiteDistance(spec.Center, site.Point);

        private static IOrderedEnumerable<SiteCandidate> RankSiteCandidates(IEnumerable<SiteCandidate> candidates, SiteSpec spec) =>
            candidates.OrderBy(site => site.Clue).ThenBy(site => SiteRank(spec, site))
                .ThenBy(site => !site.BiomeClue).ThenBy(site => site.Point.Y).ThenBy(site => site.Point.X);

        private static long SiteDistance(Point a, Point b)
        { long dx = a.X - b.X, dy = a.Y - b.Y; return dx * dx + dy * dy; }

        private static bool ActualSiteLiquid(Point point, int liquid, bool surface, out Point? unknown)
        {
            unknown = null;
            if (!WorldTileKnowledge.CellKnown(point.X, point.Y))
            {
                unknown = point;
                return false;
            }
            var tile = Main.tile[point.X, point.Y];
            if (!CompanionFishingWater.MeasureTile(tile) || tile.liquidType() != liquid) return false;
            if (!surface) return true;
            if (!WorldTileKnowledge.CellKnown(point.X, point.Y - 1))
            {
                unknown = new Point(point.X, point.Y - 1);
                return false;
            }
            return !CompanionFishingWater.MeasureTile(Main.tile[point.X, point.Y - 1]);
        }

        private static bool ActualSiteResource(Point point, SiteSpec spec, bool surface) =>
            ActualSiteResource(point, spec, surface, out _);

        private static bool ActualSiteResource(Point point, SiteSpec spec, bool surface, out Point? unknown)
        {
            unknown = null;
            if (!spec.Includes(point)) return false;
            if (spec.Ore < 0) return ActualSiteLiquid(point, spec.Liquid, surface, out unknown);
            unknown = WorldTileKnowledge.CellKnown(point.X, point.Y) ? (Point?)null : point;
            int ore = SiteOreAt(point);
            return ore >= 0 && (spec.Ore == AnySiteOre || ore == spec.Ore);
        }

        private static (SiteCandidate First, SiteCandidate Second) DistinctSurveyOptions(SiteSpec spec, SiteCandidate[] options)
        {
            if (!spec.NeedsResource || options == null || options.Length < 2) return default;
            var observed = options.Where(site => !site.Clue && ActualSiteResource(site.Point, spec, false)).ToArray();
            if (observed.Length < 2) return default;
            int remaining = 512;
            var checkedCells = new HashSet<Point>();
            foreach (var source in observed)
            {
                if (checkedCells.Contains(source.Point)) continue;
                var reached = new HashSet<Point> { source.Point };
                var search = new Queue<Point>();
                search.Enqueue(source.Point);
                bool complete = true;
                while (search.Count != 0 && remaining-- > 0)
                {
                    var point = search.Dequeue();
                    Visit(point.X - 1, point.Y); Visit(point.X + 1, point.Y);
                    Visit(point.X, point.Y - 1); Visit(point.X, point.Y + 1);
                }
                // Clues and unfinished terrain cannot establish competing
                // destinations. Only two currently observed, disconnected
                // resources require a choice. Shared wet samples are one place.
                if (complete && search.Count == 0)
                {
                    var other = observed.FirstOrDefault(site => !reached.Contains(site.Point));
                    if (other != null) return (source, other);
                }
                if (remaining <= 0) break;
                checkedCells.UnionWith(reached);

                void Visit(int x, int y)
                {
                    if (!WorldGen.InWorld(x, y, 0)) return;
                    if (!WorldTileKnowledge.CellKnown(x, y) || Main.tile[x, y] == null) { complete = false; return; }
                    var point = new Point(x, y);
                    if (ActualSiteResource(point, spec, false) && reached.Add(point)) search.Enqueue(point);
                }
            }
            return default;
        }

        private static int SiteOreAt(Point point)
        {
            if (!WorldTileKnowledge.CellKnown(point.X, point.Y)) return -1;
            var tile = Main.tile[point.X, point.Y];
            return tile?.active() == true && tile.type < TileID.Count && TileID.Sets.Ore[tile.type] ? tile.type : -1;
        }

        private string RememberSite(Actor actor, SiteSpec spec, SiteCandidate candidate, bool fixedOption = false)
        {
            long memoryEpoch = SharedWorldMemory?.Epoch ?? 0;
            foreach (var entry in siteWitnesses)
            {
                var existing = entry.Value;
                if (!ReferenceEquals(existing.Actor, actor) || existing.World != session || existing.Generation != actor.Generation ||
                    existing.MemoryEpoch != memoryEpoch || existing.FixedOption != fixedOption || existing.Candidate.Point != candidate.Point ||
                    existing.Candidate.Clue != candidate.Clue || existing.Candidate.ProbeBounds != candidate.ProbeBounds ||
                    !SameSiteSpec(existing.Spec, spec, false)) continue;
                // Reusing this witness allows identical observations to be
                // recognized as no progress. A previous live-liquid witness
                // keeps its meaning even if a later observation sees only a clue.
                existing.Candidate = candidate;
                return "site:" + entry.Key.ToString("N");
            }
            Guid id = Guid.NewGuid();
            siteWitnesses[id] = new SiteWitness { Actor = actor, Spec = spec, Candidate = candidate, FixedOption = fixedOption, World = session,
                Generation = actor.Generation, MemoryEpoch = memoryEpoch };
            siteWitnessOrder.Enqueue(id);
            if (siteWitnessOrder.Count > 128) siteWitnesses.Remove(siteWitnessOrder.Dequeue());
            return "site:" + id.ToString("N");
        }

        private bool TryResolveSite(string reference, Actor actor, out SiteWitness site)
        {
            site = null;
            return reference != null && reference.Length == 37 && reference.StartsWith("site:", StringComparison.Ordinal) &&
                Guid.TryParseExact(reference.Substring(5), "N", out Guid id) && siteWitnesses.TryGetValue(id, out site) &&
                ReferenceEquals(site.Actor, actor) && site.World == session && site.Generation == actor.Generation &&
                site.MemoryEpoch == (SharedWorldMemory?.Epoch ?? 0);
        }

        private bool TryChatSite(string reference, Actor actor, FishingAnchor anchor, string biome, string liquid, string purpose,
            string relativeTo, string relativeReference, int radius, int ore = -1)
        {
            if (!TryResolveSite(reference, actor, out var site) ||
                !TrySiteSpec(actor, anchor, biome, liquid, purpose, relativeTo, relativeReference, radius, out var expected, ore)) return false;
            var saved = site.Spec;
            // A query may change the ranking origin for an unlimited search.
            // A radius also binds its center and cannot move with the witness.
            return SameSiteSpec(saved, expected, saved.Around == "companion" && saved.Radius == 0);
        }

        private static bool SameSiteSpec(SiteSpec left, SiteSpec right, bool frozenCompanionCenter) =>
            left.Biome == right.Biome && left.Liquid == right.Liquid && left.Ore == right.Ore && left.Around == right.Around &&
            left.Reference == right.Reference && left.Purpose == right.Purpose && left.Radius == right.Radius &&
            (frozenCompanionCenter || left.Center == right.Center);
    }
}
