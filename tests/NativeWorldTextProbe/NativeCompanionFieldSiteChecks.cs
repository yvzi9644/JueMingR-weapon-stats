using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Map;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionFieldSiteChecks
    {
        internal static void Run(object context, object host, Player human, Player body, Player sibling, Action step, bool fieldChat = true)
        {
            const int width = 300, height = 170, floor = 82;
            var actor = Call(host, "Owned", body);
            var other = Call(host, "Owned", sibling);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                (long)Get(actor, "Generation"), profile.DataEpoch);
            var tiles = Main.tile;
            var map = Main.Map;
            var world = Main.ActiveWorldFileData;
            Guid oldWorldId = world.UniqueId;
            int oldWidth = Main.maxTilesX, oldHeight = Main.maxTilesY;
            float right = Main.rightWorld, bottom = Main.bottomWorld;
            var feet = new[] { human.Bottom, body.Bottom, sibling.Bottom };
            var velocities = new[] { human.velocity, body.velocity, sibling.velocity };
            var items = body.inventory.ToArray();
            var voidItems = body.bank4.item.ToArray();
            var pylonSystem = Main.PylonSystem;
            var memory = Get(host, "SharedWorldMemory");
            uint memoryTick = 1000;

            Dictionary<string, object> Criteria(string biome, string liquid, string purpose, string relative = "here") =>
                new Dictionary<string, object> { ["biome"] = biome, ["liquid"] = liquid, ["purpose"] = purpose,
                    ["relative_to"] = relative, ["radius"] = 250 };
            object Anchor() => Call(host, "CaptureTaskSendAnchor", human);
            CompanionTaskOutcome Read(Dictionary<string, object> args)
            {
                var request = new Dictionary<string, object>(args) { ["limit"] = 8 };
                return (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "query_sites", request, Anchor());
            }
            CompanionTaskSnapshot Start(string title, Dictionary<string, object> args, string finish, string site = null,
                bool preferObservedShore = false)
            {
                var accepted = new Dictionary<string, object>(args) { ["finish"] = finish };
                if (site != null) accepted["site"] = site;
                var operation = new CompanionTaskStep("investigate_site", accepted);
                var task = !preferObservedShore
                    ? (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, title, new[] { operation }, Anchor(), Guid.NewGuid())
                    : (CompanionTaskSnapshot)Call(host, "SubmitGoalTask", identity, title, new[] { operation }, Anchor(), Guid.NewGuid(),
                        Guid.NewGuid(), false, null, null, 0, null, null, 0L, false, true, null, null, null, null);
                Require(task.State == "accepted", title + " accepted by the ordinary task owner: " + task.Detail);
                return task;
            }
            CompanionTaskSnapshot Finish(CompanionTaskSnapshot task, int frames, List<string> progress = null)
            {
                for (int frame = 0; frame < frames && task.IsActive; frame++)
                {
                    step();
                    task = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, task.TaskId);
                    if (progress != null && !progress.Contains(task.Detail)) progress.Add(task.Detail);
                }
                return task;
            }
            void ClearTask() => Call(host, "StopTask", profile.OwnerId, profile.Id, null);
            void PutBody(Player player, object owner, int x)
            {
                player.Bottom = new Vector2(x * 16 + 8, floor * 16);
                player.velocity = Vector2.Zero;
                if (owner != null) Call(Get(owner, "Behavior"), "PositionChanged", player);
            }
            void Fill(Rectangle area, int liquid)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        var tile = new Tile { liquid = liquid >= 0 ? (byte)255 : (byte)0 };
                        if (liquid >= 0) tile.liquidType(liquid);
                        Main.tile[x, y] = tile;
                    }
            }
            void Index()
            {
                int cells = Main.maxTilesX * Main.maxTilesY;
                NativeQuickItemChecks.Until(() =>
                {
                    Call(memory, "Update", (ulong)++memoryTick);
                    return (bool)Get(memory, "DocumentsLoaded") &&
                        ((string)Get(memory, "SiteCoverage")).Contains(cells + "/" + cells);
                });
            }
            void RebuildField(int columns, int rows)
            {
                ClearTask();
                world.UniqueId = Guid.NewGuid();
                Main.maxTilesX = columns;
                Main.maxTilesY = rows;
                Main.rightWorld = columns * 16;
                Main.bottomWorld = rows * 16;
                Main.tile = new Tile[columns, rows];
                Main.Map = new WorldMap(columns, rows);
                Main.PylonSystem = new TeleportPylonsSystem();
                for (int x = 0; x < columns; x++)
                    for (int y = 0; y < rows; y++)
                        Main.tile[x, y] = y == floor ? Solid(TileID.Stone) : new Tile();
            }
            string TokenAt(CompanionTaskOutcome outcome, int minX, int maxX)
            {
                foreach (string row in outcome.Detail.Split('\n'))
                {
                    int open = row.IndexOf('('), split = row.IndexOf(',', open + 1), id = row.IndexOf("site:", StringComparison.Ordinal);
                    if (open >= 0 && split > open && id >= 0 && Int32.TryParse(row.Substring(open + 1, split - open - 1), out int x) &&
                        x >= minX && x <= maxX) return row.Substring(id, 37);
                }
                return null;
            }
            try
            {
                ClearTask();
                // The field specimen has its own dimensions, tiles and durable
                // observations. Reusing an earlier world ID would load an
                // unrelated terrain document into this new geometry.
                world.UniqueId = Guid.NewGuid();
                Main.maxTilesX = width; Main.maxTilesY = height;
                Main.rightWorld = width * 16; Main.bottomWorld = height * 16;
                Main.tile = new Tile[width, height];
                Main.Map = new WorldMap(width, height);
                for (int x = 0; x < width; x++)
                    for (int y = 0; y < height; y++)
                    {
                        var tile = new Tile();
                        if (y == floor || x >= 174 && x <= 270 && y > floor && y < 121)
                        { tile.active(true); tile.type = (ushort)(x >= 174 ? TileID.Sand : TileID.Stone); }
                        Main.tile[x, y] = tile;
                    }
                PutBody(human, null, 69); PutBody(body, actor, 72); PutBody(sibling, other, 50);
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.PylonSystem.Pylons.Add(new TeleportPylonInfo { PositionInTiles = new Point16(171, floor - 1), TypeOfPylon = TeleportPylonType.Desert });
                Main.PylonSystem.Pylons.Add(new TeleportPylonInfo { PositionInTiles = new Point16(158, floor - 1), TypeOfPylon = TeleportPylonType.Shimmer });
                for (int i = 0; i < body.inventory.Length; i++) body.inventory[i] = new Item();
                for (int i = 0; i < body.bank4.item.Length; i++) body.bank4.item[i] = new Item();
                body.inventory[0] = new Item(ItemID.WoodFishingPole);
                Index();

                var desert = Criteria("沙漠", "水", "fish");
                var clue = Read(desert);
                Require(clue.Detail.Contains("晶塔只能提示调查区域") && !clue.Detail.Contains("实际有液体"),
                    "a live Desert Pylon only offers an area clue without any water: " + clue.Detail);
                var shimmerGoal = Criteria(null, "微光", "stand", "companion");
                shimmerGoal.Remove("biome");
                Require(Read(shimmerGoal).Detail.Contains("微光晶塔只能提示调查区域"),
                    "a liquid-only Shimmer query can use an original pylon as a clue while the surrounding area is dry");
                var noBait = Finish(Start("往沙漠池边试钓", desert, "fish"), 6);
                Require(noBait.State == "failed" && noBait.Detail.Contains("鱼饵") &&
                    Vector2.DistanceSquared(body.Bottom, new Vector2(72 * 16 + 8, floor * 16)) < 16 * 16,
                    "native gear precondition preserves position and does not claim fishing");
                ClearTask();
                if (fieldChat) NativeCompanionFieldChatChecks.CheckMissingBait(host, body, step);

                PutBody(body, actor, 72);
                if (fieldChat) NativeCompanionContinuityChecks.Material(context, host, human, body, step);

                var shimmer = new Rectangle(82, 79, 5, 3);
                Fill(shimmer, 3);
                PutBody(body, actor, 75);
                // A small raw liquid witness is usable even before its
                // newly made pool has appeared in the world memory catalog.
                var light = Read(shimmerGoal);
                Require(light.Value != null && light.Detail.Contains("微光液体") && light.Detail.Contains("池界和落脚待核实"),
                    "fresh unregistered Shimmer liquid is reported separately from a durable pond: " + light.Detail);
                var arrival = Finish(Start("找那片亮水，过去原地等", shimmerGoal, "stay", light.Value), 420);
                var movement = GetOptional(actor, "TaskTravel");
                var navigator = Get(Get(actor, "Behavior"), "Navigator");
                Require(arrival.State == "succeeded" && arrival.Attempts.Last().Detail.Contains("留在这里等候") &&
                    movement != null && (bool)Get(movement, "Arrived") &&
                    Math.Abs(body.Center.X / 16f - 82) < 11,
                    "the native stand goal actually reaches an original nearby footing: " + arrival.State + "/" + arrival.Detail +
                    " body=" + body.Bottom + " velocity=" + body.velocity + " target=" +
                    (movement == null ? "(none)" : Convert.ToString(Get(movement, "Feet"))) + " route=" + Get(navigator, "QueryStatus") +
                    " supported=" + Get(navigator, "Supported") + " controls=" + body.controlLeft + "/" + body.controlRight);
                Vector2 settled = body.Bottom;
                for (int i = 0; i < 16; i++) step();
                Require(!body.wet && Vector2.DistanceSquared(settled, body.Bottom) < 16 * 16,
                    "the original body remains on the dry bank after completing the stand action");
                Console.WriteLine("PASS field site Shimmer liquid: current unregistered witness to actual persistent dry bank standby at " + body.Bottom);
                ClearTask();
                PutBody(body, actor, 75);
                if (fieldChat) NativeCompanionContinuityChecks.Shimmer(context, host, human, body, sibling, step, shimmer);
                PutBody(body, actor, 75);
                if (fieldChat) NativeCompanionFieldChatChecks.CheckShimmer(host, body, step, shimmer);

                Fill(shimmer, -1);
                var wrong = new Rectangle(84, 80, 14, 8);
                var dry = new Rectangle(127, 80, 15, 8);
                var real = new Rectangle(241, 80, 9, 10);
                Fill(wrong, 0); Fill(dry, 0); Fill(real, 0);
                for (int x = 84; x < 99; x++) Main.tile[x, 88] = Solid(TileID.Stone);
                for (int x = 127; x < 142; x++) Main.tile[x, 88] = Solid(TileID.Stone);
                var dirty = new Rectangle(79, 74, 176, 19);
                Call(memory, "Mark", dirty, true);
                PutBody(body, actor, 77);
                Index();
                var observed = Read(desert);
                var wrongRef = TokenAt(observed, 84, 98);
                var dryRef = TokenAt(observed, 127, 142);
                Require(wrongRef != null && dryRef != null && TokenAt(observed, 241, 249) != null,
                    "real raw local and indexed water are available without pretending candidate points are archive entries: " + observed.Detail);

                var move = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "site", ["reference"] = wrongRef });
                var wrongTask = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "核实沙漠池", new[] { move }, Anchor(), Guid.NewGuid());
                var badBiome = Finish(wrongTask, 1500);
                var wrongTravel = GetOptional(actor, "TaskTravel");
                Require(badBiome.State == "failed" && badBiome.Detail.Contains("原版没有判定为沙漠") && !body.ZoneDesert,
                    "the original body inspects both banks of this particular pool and rejects the wrong original biome: " +
                    badBiome.State + "/" + badBiome.Detail + " body=" + body.Bottom + " target=" +
                    (wrongTravel == null ? "(none)" : Convert.ToString(Get(wrongTravel, "Feet"))));

                Fill(wrong, -1);
                Fill(dry, -1);
                for (int x = wrong.Left; x < wrong.Right; x++) Main.tile[x, floor] = Solid(TileID.Stone);
                for (int x = dry.Left; x < dry.Right; x++) Main.tile[x, floor] = Solid(TileID.Stone);
                Call(memory, "Mark", Rectangle.Union(wrong, dry), true);
                Index();
                // Leave the old site handle intact, as if the pool drained
                // between the model's result and task admission.
                var pages = (IDictionary)Get(Get(memory, "live"), "Pages");
                int pageId = 80 / 50 * ((width + 49) / 50) + 241 / 50;
                var oldStyleSamples = (IDictionary)Get(pages[pageId], "Samples");
                Require(oldStyleSamples.Contains(0x20000), "current world scan has a new surface sample for water");
                oldStyleSamples.Remove(0x20000); // real page in the older 74eaf7ef shape retains its verified amount
                Set(pages[pageId], "SiteParts", null);
                var legacyDesert = new Dictionary<string, object>(desert) { ["radius"] = 249 };
                Require(Read(legacyDesert).Detail.Contains("当前区域索引线索"), "existing index without a water sample still offers an actual area to investigate");
                body.inventory[5] = new Item(ItemID.Worm) { stack = 20 };
                PutBody(body, actor, 151);
                var activity = new List<string>();
                var fish = Finish(Start("挑离我近的合格沙地池，到后一直钓", desert, "fish", dryRef), 2800, activity);
                var actualFishing = GetOptional(actor, "Fishing");
                Require(fish.State == "succeeded" && actualFishing != null && (bool)Get(actualFishing, "CastConfirmed") &&
                    body.ZoneDesert && body.Center.X / 16f > 227 &&
                    Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet) &&
                    activity.Any(line => line.Contains("液体已变化")),
                    "a drained nearer candidate is rechecked, and the different unmarked pool yields the actor's real ongoing wet float: " +
                    fish.State + "/" + fish.Detail + " position=" + body.Center + " biome=" + body.ZoneDesert + " progress=" + String.Join(" | ", activity.Take(20)));
                for (int i = 0; i < 16; i++) step();
                Require(ReferenceEquals(actualFishing, GetOptional(actor, "Fishing")), "finishing the finite receipt keeps the actual persistent fishing activity");
                Console.WriteLine("PASS field sites: live pylon clue only, referred shallow Shimmer and actual standby, no bait, wrong biome, dry nearer site, and a real persistent wet cast at the separate unmarked desert pool.");
                Fill(real, 2);
                bool HasWetLine() => Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet);
                for (int i = 0; i < 160 && ((bool)Get(actualFishing, "CastConfirmed") || HasWetLine()); i++) step();
                Require(ReferenceEquals(actualFishing, GetOptional(actor, "Fishing")) && !(bool)Get(actualFishing, "CastConfirmed") &&
                    !HasWetLine(),
                    "a genuine liquid-type change invalidates the persistent water-cast without completing a different fishing goal");
                Console.WriteLine("PASS field sites: converting the established water pool to honey retires its native wet line.");
                Fill(real, 0);
                Call(memory, "Mark", real, true);
                Index();
                ClearTask();
                PutBody(body, actor, 232);
                if (fieldChat)
                {
                    NativeCompanionFieldChatChecks.CheckDesert(host, body, step, real);
                    Index(); // The partial-catch scenario restored its two edited pools.
                }

                ClearTask();
                // This column is just outside the former centre +/-24
                // lookup. Use only its page witness, with no fallback to a
                // different clue, so reaching it proves the legacy path.
                Fill(new Rectangle(100, 79, 1, 3), 0);
                for (int x = 102; x <= 147; x++)
                    for (int y = 89; y <= 133; y++) Main.tile[x, y] = Solid(TileID.SnowBlock);
                Call(memory, "Mark", new Rectangle(100, 77, 48, 57), true);
                PutBody(body, actor, 118);
                Index();
                int edgePageId = 79 / 50 * ((width + 49) / 50) + 100 / 50;
                var edgeSamples = (IDictionary)Get(pages[edgePageId], "Samples");
                Require(edgeSamples.Contains(0x20000), "a current native scan witnessed the page-edge liquid");
                edgeSamples.Remove(0x20000);
                Set(pages[edgePageId], "SiteParts", null);
                var snow = Criteria("雪原", "水", "stand", "companion");
                snow["radius"] = 19;
                var edge = Read(snow);
                var edgeRef = TokenAt(edge, 125, 125);
                Require(edgeRef != null && edge.Detail.Contains("当前区域索引线索") && TokenAt(edge, 100, 100) == null,
                    "old snow page offers a verified count clue without claiming the actual edge coordinate: " + edge.Detail);
                var edgeMove = new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "site", ["reference"] = edgeRef });
                var edgeResult = Finish((CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "去雪原水边", new[] { edgeMove },
                    Anchor(), Guid.NewGuid()), 900);
                Require(edgeResult.State == "succeeded" && body.ZoneSnow && !body.wet && Math.Abs(body.Center.X / 16f - 100) < 8,
                    "a separately verified original snow biome route reaches the wet edge through the exact old page: " +
                    edgeResult.State + "/" + edgeResult.Detail + " position=" + body.Center + " snow=" + body.ZoneSnow);
                Console.WriteLine("PASS field sites: old unsampled page at (125,75) refines to real Snow water on first column x100 and original dry arrival.");

                ClearTask();
                // Both shores meet the original desert count from the
                // broader scene. Only the far pool's own page has the
                // coarse hint, and the companion starts nearer that pool.
                for (int x = 150; x < 200; x++)
                    for (int y = floor; y < 100; y++)
                        if (Main.tile[x, y].nactive() && Main.tile[x, y].type == TileID.Sand)
                            Main.tile[x, y] = Solid(TileID.Stone);
                for (int x = 138; x < 286; x++)
                    for (int y = 100; y < 137; y++) Main.tile[x, y] = Solid(TileID.Sand);
                var nearPool = new Rectangle(192, 80, 8, 10);
                Fill(nearPool, 0);
                Call(memory, "Mark", new Rectangle(138, 77, 148, 61), true);
                PutBody(human, null, 207);
                PutBody(body, actor, 232);
                Index();
                var nearPage = (IDictionary)Get(pages[pageId - 1], "Counts");
                var farPage = (IDictionary)Get(pages[pageId], "Counts");
                Require(!nearPage.Contains((int)TileID.Sand) && (int)farPage[(int)TileID.Sand] >= 28,
                    "native material pages provide deliberately opposite coarse biome evidence");
                var two = Read(desert);
                var nearRef = TokenAt(two, nearPool.Left, nearPool.Right - 1);
                var farRef = TokenAt(two, real.Left, real.Right - 1);
                Require(nearRef != null && farRef != null && two.Value == nearRef,
                    "current pool witnesses rank by distance from the player despite the farther sandier page: " + two.Detail);
                bool WetAt(Rectangle pool) => Main.projectile.Any(p => p.active && p.bobber && p.wet &&
                    p.owner == body.whoAmI && pool.Contains(p.Center.ToTileCoordinates()));
                var farCast = new CompanionTaskStep("fish_at", new Dictionary<string, object> { ["destination"] = "site", ["reference"] = farRef });
                var farResult = Finish((CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "核实远水池", new[] { farCast },
                    Anchor(), Guid.NewGuid()), 1400);
                Require(farResult.State == "succeeded" && body.ZoneDesert && WetAt(real),
                    "the competing farther pool is itself verified by original desert and owned wet bobber: " + farResult.Detail);
                ClearTask();
                PutBody(body, actor, 232);
                var nearest = Start("去离我近的实际沙漠水池钓鱼", desert, "fish", farRef);
                PutBody(human, null, 236); // The submitted role reference is frozen at x207.
                var nearestResult = Finish(nearest, 2400);
                Require(nearestResult.State == "succeeded" && body.ZoneDesert && WetAt(nearPool) && !WetAt(real),
                    "the measured commission casts in the nearer originally qualified pool rather than the supplied far hint: " +
                    nearestResult.Detail + " body=" + body.Center);
                Console.WriteLine("PASS field sites: two original desert wet casts, nearest from the player's frozen x207 despite the farther sandier page and supplied far hint.");

                RebuildField(550, 230);
                var shallow = new Rectangle(418, floor - 1, 2, 1);
                var ample = new Rectangle(438, floor, 10, 9);
                for (int x = 385; x <= 515; x++)
                    for (int y = 90; y < 130; y++) Main.tile[x, y] = Solid(TileID.Sand);
                Fill(shallow, 0); Fill(ample, 0);
                Main.PylonSystem.Pylons.Add(new TeleportPylonInfo
                {
                    PositionInTiles = new Point16(435, floor - 1), TypeOfPylon = TeleportPylonType.Desert
                });
                PutBody(human, null, 370); PutBody(body, actor, 371); PutBody(sibling, other, 65);
                Call(memory, "Update", (ulong)++memoryTick);
                var cold = Start("从基地出发，换同页的合格沙漠水池", desert, "fish");
                int targetPage = (floor / 50) * ((Main.maxTilesX + 49) / 50) + ample.Left / 50;
                int firstPageAt = -1, firstMovementAt = -1, firstRejectedAt = -1, cellsAtPage = -1;
                bool choseShallow = false;
                var initialFeet = body.Bottom;
                for (int frame = 0; frame < 4200 && cold.IsActive; frame++)
                {
                    Call(memory, "Update", (ulong)++memoryTick);
                    step();
                    var active = GetOptional(actor, "TaskWork");
                    var current = active == null ? null : GetOptional(active, "Current");
                    var siteWork = current == null ? null : GetOptional(current, "State");
                    var chosen = siteWork == null ? null : GetOptional(siteWork, "Chosen");
                    if (chosen != null && !(bool)Get(chosen, "Clue"))
                        choseShallow |= shallow.Contains((Point)Get(chosen, "Point"));
                    if (siteWork != null && Get(siteWork, "Tried") is IEnumerable<Point> tried)
                        choseShallow |= tried.Any(shallow.Contains);
                    var liveIndex = Get(memory, "live");
                    var currentPages = (IDictionary)Get(liveIndex, "Pages");
                    if (firstPageAt < 0 && currentPages.Contains(targetPage))
                    {
                        firstPageAt = frame;
                        cellsAtPage = (int)Get(liveIndex, "KnownCells");
                    }
                    if (firstMovementAt < 0 && Vector2.DistanceSquared(initialFeet, body.Bottom) > 8 * 8) firstMovementAt = frame;
                    cold = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, cold.TaskId);
                    if (firstRejectedAt < 0 && cold.Detail.Contains("水量")) firstRejectedAt = frame;
                }
                Require(firstPageAt >= 0 && cellsAtPage < Main.maxTilesX * Main.maxTilesY / 3 && choseShallow &&
                    firstRejectedAt >= 0 && firstMovementAt >= 0 && cold.State == "succeeded" && body.ZoneDesert && WetAt(ample),
                    "priority page, actual rejection of its nearer shallow part, then real movement and wet cast at its separate ample part: " +
                    $"{cold.State}/{cold.Detail} pageFrame={firstPageAt} cells={cellsAtPage} shallow={choseShallow} " +
                    $"rejectFrame={firstRejectedAt} movementFrame={firstMovementAt} feet={body.Bottom}");
                Console.WriteLine($"PASS field sites cold same page {targetPage}: index at {firstPageAt}, {cellsAtPage} covered cells; " +
                    $"shallow rejected at {firstRejectedAt}, first body movement at {firstMovementAt}, second wet pool={ample}.");

                RebuildField(250, 230);
                var behindWall = new Rectangle(92, floor, 11, 9);
                for (int x = 67; x <= 152; x++)
                    for (int y = 90; y < 132; y++) Main.tile[x, y] = Solid(TileID.Sand);
                Fill(behindWall, 0);
                Main.tile[85, floor - 1] = Solid(TileID.Stone);
                Main.tile[85, floor - 2] = Solid(TileID.Stone);
                PutBody(human, null, 82); PutBody(body, actor, 82); PutBody(sibling, other, 70);
                Call(memory, "Update", (ulong)++memoryTick);
                var wallTarget = behindWall.Location.ToWorldCoordinates(8, 0);
                Require(!Collision.CanHitLine(body.Center, 1, 1, wallTarget, 1, 1),
                    "the previous point ray is blocked by a real short stone wall");
                Vector2 wallStand = body.Bottom;
                var wallCast = Finish(Start("已在沙漠湖边，从短墙后下竿", desert, "fish"), 1000);
                Require(wallCast.State == "succeeded" && body.ZoneDesert && WetAt(behindWall) &&
                    Vector2.DistanceSquared(body.Bottom, wallStand) < 8 * 8,
                    "same production task keeps its real current feet when a native cast can arc over the wall: " +
                    $"{wallCast.State}/{wallCast.Detail} feet={body.Bottom}/{wallStand}");
                Console.WriteLine($"PASS field sites blocked straight ray at {wallStand}, same feet and actual wet float over short wall.");

                RebuildField(450, 230);
                var sectionEdgePool = new Rectangle(193, floor, 16, 9);
                var knownPool = new Rectangle(170, floor, 10, 9);
                Fill(sectionEdgePool, 0);
                Fill(knownPool, 0);
                PutBody(human, null, 187); PutBody(body, actor, 187); PutBody(sibling, other, 160);
                var formerSections = Main.sectionManager;
                int formerMode = Main.netMode;
                Main.sectionManager = new WorldSections(3, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                try
                {
                    Call(host, "SetFishing", profile.OwnerId, profile.Id, false);
                    Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true),
                        "public fixed-bank activity admitted near two distinct raw water surfaces");
                    var bankActivity = Get(actor, "Fishing");
                    for (int i = 0; i < 45 && !(bool)Get(bankActivity, "Hold"); i++) step();
                    Require((bool)Get(bankActivity, "Hold") && body.Bottom.ToTileCoordinates().X == 187,
                        "the initial original body is stationary in the loaded section: " + body.Bottom + " / " + GetOptional(bankActivity, "Status"));
                    int deferredAt = -1;
                    Vector2 bankFeet = body.Bottom;
                    Call(bankActivity, "ResetWater", bankFeet);
                    void SearchWithOriginalSections()
                    {
                        // Keep the isolated body's native projectiles local. The
                        // real search itself reads vanilla client section flags.
                        Main.netMode = 1;
                        try { Call(host, "AdvanceFishingSearch", actor); }
                        finally { Main.netMode = formerMode; }
                    }
                    for (int frame = 0; frame < 450; frame++)
                    {
                        SearchWithOriginalSections();
                        var deferred = GetOptional(bankActivity, "DeferredSurfaces") as IEnumerable;
                        if (deferredAt < 0 && deferred != null && deferred.Cast<object>().Any(saved =>
                            Get(saved, "Item1") is int index && index == 0 &&
                            GetOptional(saved, "Item2") is Point missing && Netplay.GetSectionX(missing.X) == 1 &&
                            GetOptional(saved, "Item3") != null)) deferredAt = frame;
                        var planned = GetOptional(bankActivity, "Cast");
                        if (planned != null && (bool)Get(planned, "Found")) break;
                    }
                    var alternative = GetOptional(bankActivity, "Cast");
                    Require(alternative != null && (bool)Get(alternative, "Found") &&
                        knownPool.Contains((Point)Get(alternative, "WetCell")) && deferredAt >= 0 &&
                        !Main.sectionManager.SectionLoaded(1, 0),
                        "the first surface's pending original section and measuring cursor survive while a later known surface earns a cast: " +
                        $"deferred={deferredAt}, status={GetOptional(bankActivity, "Status")}");
                    for (int i = 0; i < 180 && !WetAt(knownPool); i++) step();
                    Require(WetAt(knownPool) && !WetAt(sectionEdgePool) && !Main.sectionManager.SectionLoaded(1, 0) &&
                        ReferenceEquals(bankActivity, GetOptional(actor, "Fishing")) && Vector2.DistanceSquared(bankFeet, body.Bottom) < 8 * 8,
                        "the same fixed-bank body actually sends and wets a native float in the later known pool while the other section is unacknowledged");
                    Console.WriteLine($"PASS fixed bank original water choice: first surface waits on vanilla section 1/0 at {deferredAt}; second at {knownPool} gets a native wet float from {bankFeet}.");

                    Call(host, "SetFishing", profile.OwnerId, profile.Id, false);
                    Fill(knownPool, -1);
                    Call(host, "SetFishing", profile.OwnerId, profile.Id, true);
                    bankActivity = Get(actor, "Fishing");
                    for (int i = 0; i < 45 && !(bool)Get(bankActivity, "Hold"); i++) step();
                    Call(bankActivity, "ResetWater", body.Bottom);
                    for (int i = 0; i < 200 && !(bool)Get(bankActivity, "WaterTerrainPending"); i++) SearchWithOriginalSections();
                    var retainedPonds = ((IEnumerable)Get(bankActivity, "DeferredSurfaces")).Cast<object>()
                        .Select(saved => GetOptional(saved, "Item3")).Where(saved => saved != null).ToArray();
                    Require(retainedPonds.Length > 0 && (bool)Get(bankActivity, "WaterTerrainPending") &&
                        !(bool)Get(bankActivity, "SiteWaterExhausted"),
                        "with no usable alternative, no confirmed negative is emitted for the withheld section");
                    Main.sectionManager.SetSectionLoaded(1, 0);
                    for (int i = 0; i < 240; i++)
                    {
                        SearchWithOriginalSections();
                        var resumed = GetOptional(bankActivity, "Cast");
                        if (resumed != null && (bool)Get(resumed, "Found")) break;
                    }
                    Require(retainedPonds.Any(pond => ReferenceEquals(pond, GetOptional(bankActivity, "Pond"))),
                        "the arriving original section continues a retained measuring cursor for this same activity");
                    for (int i = 0; i < 180 && !WetAt(sectionEdgePool); i++) step();
                    Require(WetAt(sectionEdgePool) && ReferenceEquals(bankActivity, GetOptional(actor, "Fishing")),
                        "original wet float in the previously unknown pond after the section becomes known");
                    Console.WriteLine("PASS fixed bank original water resume: unknown-only activity holds its measurement until section 1/0 arrives, then the same activity wets its original float.");
                }
                finally
                {
                    Main.netMode = formerMode;
                    Main.sectionManager = formerSections;
                    Call(host, "SetFishing", profile.OwnerId, profile.Id, false);
                }

                RebuildField(450, 230);
                var missingScenePool = new Rectangle(176, floor - 1, 10, 9);
                var loadedScenePool = new Rectangle(91, floor - 1, 10, 9);
                Fill(missingScenePool, 0);
                Fill(loadedScenePool, 0);
                for (int x = 82; x < 255; x++)
                    for (int y = 100; y < 137; y++) Main.tile[x, y] = Solid(TileID.Sand);
                PutBody(human, null, 177);
                PutBody(body, actor, 139);
                PutBody(sibling, other, 65);
                Index();
                var needsScene = Start("到岸后等待原版群系的缺格", desert, "fish");
                for (int i = 0; i < 120 && GetOptional(actor, "TaskTravel") == null; i++) step();
                var sceneTravel = GetOptional(actor, "TaskTravel");
                Require(needsScene.IsActive && sceneTravel != null, "an original stand was offered on the first site");
                var sceneFeet = (Vector2)Get(sceneTravel, "Feet");
                body.Bottom = sceneFeet;
                body.velocity = Vector2.Zero;
                for (int i = 0; i < 12 && !(bool)Get(sceneTravel, "Arrived"); i++) Call(host, "Control", actor);
                Require((bool)Get(sceneTravel, "Arrived") && body.Bottom.ToTileCoordinates().X < 200 && !body.wet,
                    "original navigation accepts the real dry stand in the known section");
                var sceneExecution = Get(Get(actor, "TaskWork"), "Current");
                var measuredScene = Get(sceneExecution, "State");
                // Publish the already loaded backup's observation before
                // injecting section flags into the native scene consumer.
                bool observedBackup = false;
                for (int i = 0; i < 12 && !observedBackup; i++)
                {
                    foreach (var candidate in (IEnumerable)Call(host, "ReadSiteCandidates", actor,
                        Get(measuredScene, "Spec"), Get(measuredScene, "Index"), false, 64))
                    {
                        Call(measuredScene, "Add", candidate);
                        observedBackup |= !(bool)Get(candidate, "Clue") && loadedScenePool.Contains((Point)Get(candidate, "Point"));
                    }
                }
                Require(observedBackup || ((IEnumerable)Get(measuredScene, "Observed")).Cast<object>()
                    .Any(candidate => loadedScenePool.Contains((Point)Get(candidate, "Point"))),
                    "the original task has a verified alternate observation in the loaded section");
                var sectionsBeforeMark = Main.sectionManager;
                Main.sectionManager = new WorldSections(3, 2);
                Main.sectionManager.SetSectionLoaded(0, 0);
                try
                {
                    Main.netMode = 1;
                    Call(host, "InvalidateActorEnvironment", actor);
                    PumpSiteOnly();
                    var atGap = SiteState();
                    var deferred = ((IEnumerable)Get(atGap, "Deferred")).Cast<object>().Single();
                    var missing = (Point)Get(deferred, "Missing");
                    Require(Netplay.GetSectionX(missing.X) == 1 &&
                        !(bool)Get(deferred, "BiomeRejected") && ReferenceEquals(Get(deferred, "Travel"), sceneTravel),
                        "arrived candidate stores the missing original biome section and keeps its native contact without rejection");
                    for (int i = 0; i < 30 && !Chose(loadedScenePool); i++) PumpSiteOnly();
                    Require(Chose(loadedScenePool) && !Main.sectionManager.SectionLoaded(1, 0),
                        "another loaded pool is actually chosen before the missing original section arrives");
                    Fill(loadedScenePool, -1);
                    Main.sectionManager.SetSectionLoaded(1, 0);
                    bool reopened = false;
                    for (int i = 0; i < 60 && !reopened; i++)
                    {
                        PumpSiteOnly();
                        reopened = Chose(missingScenePool) && !((IEnumerable)Get(SiteState(), "Deferred")).Cast<object>().Any();
                    }
                    Require(reopened, "original section confirmation reopens the exact candidate after the alternative drains");
                    Console.WriteLine("PASS R5 field biome gap: native dry contact preserved, another loaded site chosen, primary section ACK reopens the original candidate.");

                    void PumpSiteOnly()
                    {
                        // Keep the original local body lease and invoke the
                        // admitted site's actual consumer with client flags.
                        // The original section manager still owns visibility.
                        bool granted = false;
                        for (int frame = 0; frame < 3 && !granted; frame++)
                        {
                            NativeQuickItemChecks.BeginWorldStep();
                            Call(host, "EnsureTaskSearchFrame");
                            granted = (bool)Call(host, "TaskSearchTurn", actor);
                        }
                        Require(granted, "the ordinary frame scheduler granted this isolated native site consumer a real slice");
                        Call(host, "TaskInvestigateSite", sceneExecution);
                    }
                    object SiteState() => Get(sceneExecution, "State");
                    bool Chose(Rectangle pool) => GetOptional(SiteState(), "Chosen") is object choice &&
                        !(bool)Get(choice, "Clue") && pool.Contains((Point)Get(choice, "Point"));
                }
                finally
                {
                    Main.netMode = formerMode;
                    Main.sectionManager = sectionsBeforeMark;
                    ClearTask();
                }

                RebuildField(250, 230);
                for (int x = 67; x <= 152; x++)
                    for (int y = 100; y < 142; y++) Main.tile[x, y] = Solid(TileID.Sand);
                var coveredSurface = new Rectangle(92, floor - 2, 4, 21);
                var lowerSurface = new Rectangle(96, floor, 8, 19);
                Fill(coveredSurface, 0); Fill(lowerSurface, 0);
                for (int x = 91; x <= 96; x++) Main.tile[x, floor - 4] = Solid(TileID.Stone);
                for (int y = floor - 3; y <= floor + 2; y++) Main.tile[91, y] = Solid(TileID.Stone);
                for (int y = floor - 3; y < floor; y++) Main.tile[96, y] = Solid(TileID.Stone);
                PutBody(human, null, 82); PutBody(body, actor, 82); PutBody(sibling, other, 70);
                Index();
                var terraceRef = TokenAt(Read(desert), coveredSurface.Left, coveredSurface.Right - 1);
                Require(terraceRef != null, "the upper connected surface is independently observed as the original site reference");
                var terraceTask = new CompanionTaskStep("fish_at", new Dictionary<string, object>
                    { ["destination"] = "site", ["reference"] = terraceRef });
                var terrace = Finish((CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "到同一个池较低的露天水面钓鱼",
                    new[] { terraceTask }, Anchor(), Guid.NewGuid()), 1500);
                var terraceFishing = GetOptional(actor, "Fishing");
                Require(terrace.State == "succeeded" && body.ZoneDesert && WetAt(lowerSurface) && terraceFishing != null &&
                    (int)Get(Get(terraceFishing, "RequiredPond"), "Row") == coveredSurface.Top &&
                    (int)Get(Get(terraceFishing, "Pond"), "Row") == lowerSurface.Top,
                    $"native wet cast uses the lower connected surface while retaining the original measured upper pool: {terrace.State}/{terrace.Detail}");
                Console.WriteLine("PASS field sites one connected pool with different water surface heights and native wet float at the lower opening.");

                RebuildField(450, 230);
                var connectedA = new Rectangle(365, 104, 5, 18);
                var connectedB = new Rectangle(374, 104, 10, 18);
                Fill(new Rectangle(330, floor, 100, 1), -1);
                for (int x = 330; x <= 430; x++) Main.tile[x, 104] = Solid(TileID.Stone);
                Fill(connectedA, 0);
                Fill(connectedB, 0);
                Fill(new Rectangle(370, 121, 4, 1), 0);
                for (int x = 364; x <= 370; x++) Main.tile[x, 102] = Solid(TileID.Stone);
                for (int y = 103; y <= 120; y++)
                    for (int x = 370; x <= 373; x++) Main.tile[x, y] = Solid(TileID.Stone);
                body.Bottom = human.Bottom = new Vector2(384 * 16 + 8, 104 * 16);
                body.velocity = human.velocity = Vector2.Zero;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                CheckSlicedBridge();
                var bothSurfaces = Criteria(null, "水", "fish");
                bothSurfaces.Remove("biome");
                var evidence = Read(bothSurfaces);
                var chosenA = TokenAt(evidence, connectedA.Left, connectedA.Right - 1);
                Require(chosenA != null && TokenAt(evidence, connectedB.Left, connectedB.Right - 1) != null,
                    "the same indexed component has both separated surface witnesses: " + evidence.Detail);
                NativeCompanionFieldChatChecks.CheckExplicitPool(host, body, step, chosenA, accepted =>
                {
                    var bondedTask = Finish(accepted, 2200);
                    var bondedActivity = GetOptional(actor, "Fishing");
                    Require(bondedTask.State == "succeeded" && bondedActivity != null && WetAt(connectedB) && !WetAt(connectedA) &&
                        connectedA.Contains((Point)Get(Get(bondedActivity, "RequiredPond"), "Start")) &&
                        connectedB.Contains((Point)Get(Get(bondedActivity, "Pond"), "Start")),
                        "an explicit first entry proves the connected alternate surface and wets a real bobber there: " +
                        bondedTask.Detail + " body=" + body.Bottom);
                    var bridge = new Point(371, 121);
                    var formerBridge = Main.tile[bridge.X, bridge.Y];
                    Main.tile[bridge.X, bridge.Y] = new Tile();
                    try
                    {
                        Call(memory, "Mark", new Rectangle(bridge.X, bridge.Y, 1, 1), true);
                        for (int i = 0; i < 260 && WetAt(connectedB); i++) step();
                        Require(!WetAt(connectedB), "the old alternate float withdraws when it separates from the selected pool");
                        for (int i = 0; i < 180; i++)
                        {
                            step();
                            Require(!WetAt(connectedB), "the original selected task may not re-cast into that now independent pool");
                        }
                        Require(((Guid)Get(actor, "TaskControlId")) == accepted.TaskId,
                            "losing the joined opening preserves the original selected activity identity");
                        Console.WriteLine("PASS R5 exact pool withdrawal: native bridge edit retires the B float and keeps the active goal on its original pool.");
                    }
                    finally
                    {
                        Main.tile[bridge.X, bridge.Y] = formerBridge;
                        Call(memory, "Mark", new Rectangle(bridge.X, bridge.Y, 1, 1), true);
                    }
                });
                Console.WriteLine("PASS R5 field site: one 274-cell indexed pond, two same-height entries and a real cast in the connected open entry.");

                void CheckSlicedBridge()
                {
                    var source = Call(host, "NewPondObservation", connectedA.Location);
                    var target = Call(host, "NewPondObservation", connectedB.Location);
                    bool bridgeRead = false;
                    var bridge = new Point(371, 121);
                    Func<int, int, Tile> read = (x, y) =>
                    {
                        bridgeRead |= new Point(x, y) == bridge;
                        return Main.tile[x, y];
                    };
                    Require(Call(source, "Advance", 400, read).ToString() == "Ready" &&
                        Call(target, "Advance", 400, read).ToString() == "Ready", "each measured native surface is available");
                    bridgeRead = false;
                    var link = Call(host, "CurrentPondLink", null, source, target);
                    string untilBridge = null;
                    for (int i = 0; i < 400 && !bridgeRead; i++) untilBridge = Call(link, "Advance", 1, read).ToString();
                    Require(bridgeRead && untilBridge == "Pending", "the only bridge was actually read before the proof completed");
                    Call(memory, "Mark", new Rectangle(430, 179, 1, 1), true);
                    Require(ReferenceEquals(link, Call(host, "CurrentPondLink", link, source, target)),
                        "an unrelated original edit preserves the in-flight link cursor");
                    var priorBridge = Main.tile[bridge.X, bridge.Y];
                    Main.tile[bridge.X, bridge.Y] = new Tile();
                    Call(memory, "Mark", new Rectangle(bridge.X, bridge.Y, 1, 1), true);
                    var fresh = Call(host, "CurrentPondLink", link, source, target);
                    Require(!ReferenceEquals(link, fresh), "an edit to the already read bridge resets the in-flight proof");
                    string outcome = "Pending";
                    for (int i = 0; i < 40 && outcome == "Pending"; i++)
                        outcome = Call(fresh, "Advance", 20, read).ToString();
                    Require(outcome == "Ready" && !(bool)Get(fresh, "Connected"),
                        "the mixed-generation link cannot falsely join the two surfaces");
                    Main.tile[bridge.X, bridge.Y] = priorBridge;
                    Call(memory, "Mark", new Rectangle(bridge.X, bridge.Y, 1, 1), true);
                    Index();
                    Console.WriteLine("PASS R5 sliced bridge: unrelated edit preserved the cursor; a read bridge edit invalidated the mixed proof.");
                }

                RebuildField(250, 230);
                var scopedA = new Rectangle(71, floor - 1, 9, 9);
                var scopedB = new Rectangle(88, floor - 1, 9, 9);
                Fill(scopedA, 0);
                Fill(scopedB, 0);
                PutBody(human, null, 80);
                PutBody(body, actor, 84);
                PutBody(sibling, other, 65);
                Index();
                var localScope = Criteria(null, "水", "fish");
                localScope.Remove("biome");
                localScope["radius"] = 5;
                var scoped = Finish(Start("发话处五格以内钓鱼", localScope, "fish", preferObservedShore: true), 2200);
                var scopedActivity = GetOptional(actor, "Fishing");
                var scopedBobber = NativeCompanionFishingLineChecks.WetBobber(body);
                Require(scoped.State == "succeeded" && scopedActivity != null && WetAt(scopedA) && !WetAt(scopedB) &&
                    scopedA.Contains((Point)Get(Get(scopedActivity, "RequiredPond"), "Start")) &&
                    scopedBobber != null && Math.Abs(scopedBobber.Center.ToTileCoordinates().X - 80) <= 4,
                    "the more convenient independent pool cannot replace the send-point range: " + scoped.Detail +
                    " wet=" + scopedBobber?.Center.ToTileCoordinates());
                Console.WriteLine("PASS R5 field site: original local shortcut, A and B each 81 cells, frozen radius chose A and actual bobber wet within range.");

                RebuildField(250, 230);
                for (int x = 67; x <= 152; x++)
                    for (int y = 90; y < 132; y++) Main.tile[x, y] = Solid(TileID.Sand);
                Fill(behindWall, 0);
                for (int x = 83; x <= 85; x++) Main.tile[x, floor - 5] = Solid(TileID.Stone);
                for (int y = floor - 4; y <= floor - 1; y++) Main.tile[85, y] = Solid(TileID.Stone);
                Main.tile[85, floor - 1].halfBrick(true);
                PutBody(human, null, 82); PutBody(body, actor, 82); PutBody(sibling, other, 70);
                Call(memory, "Update", (ulong)++memoryTick);
                var slitProbe = new Vector2(84 * 16 + 8, (floor - 1) * 16 + 3);
                float ThroughSlit(int size)
                {
                    var start = slitProbe - new Vector2(size / 2);
                    var current = start;
                    for (int i = 0; i < 32; i++)
                    {
                        var hit = Collision.TileCollision(current, Vector2.UnitX, size, size);
                        if (hit.X < .9f) break;
                        current += hit;
                    }
                    return current.X - start.X;
                }
                float pointSweep = ThroughSlit(1), bobberSweep = ThroughSlit(14);
                Require(pointSweep == 32 && bobberSweep < 32,
                    $"the original swept collision admits a point through the slit but stops the 14-pixel float: {pointSweep}/{bobberSweep}");
                var slitCriteria = new Dictionary<string, object>(desert) { ["quantity"] = 1, ["item_type"] = (int)ItemID.Bass };
                var slitCast = Start("从窄缝错误岸位换到同池可钓岸位", slitCriteria, "fish");
                int bassBefore = body.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack);
                Point brokenStand = body.Bottom.ToTileCoordinates();
                var revisedStands = new List<Point>();
                int refusedAt = -1;
                bool wetAfterChange = false;
                for (int frame = 0; frame < 5000 && slitCast.IsActive; frame++)
                {
                    step();
                    slitCast = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, slitCast.TaskId);
                    if (refusedAt < 0 && slitCast.Detail.Contains("该站位没有得到"))
                    {
                        refusedAt = frame;
                        Require(NativeCompanionFishingLineChecks.WetBobber(body) == null,
                            "the exhausted exact starting stance has no original wet float");
                        // Same material page, outside all tested trajectories.
                        // This edit must not make the old stand eligible again.
                        Main.tile[84, 96] = Solid(TileID.Stone);
                        Call(memory, "Mark", new Rectangle(84, 96, 1, 1), true);
                    }
                    var held = GetOptional(actor, "Fishing");
                    if (refusedAt < 0 || held == null) continue;
                    var nextStand = ((Vector2)Get(held, "FeetGoal")).ToTileCoordinates();
                    if (!revisedStands.Contains(nextStand)) revisedStands.Add(nextStand);
                    if (!wetAfterChange && WetAt(behindWall))
                    {
                        wetAfterChange = true;
                        NativeCompanionFishingLineChecks.DefineBite(NativeCompanionFishingLineChecks.WetBobber(body), ItemID.Bass);
                    }
                }
                Require(refusedAt >= 0 && revisedStands.Count > 0 && !revisedStands.Contains(brokenStand) &&
                    slitCast.State == "succeeded" && body.ZoneDesert && wetAfterChange &&
                    body.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack) == bassBefore + 1,
                    "the missed stance survives an unrelated edit, and another real stand yields a wet float and native item in the same pond: " +
                    $"{slitCast.State}/{slitCast.Detail} first={brokenStand} rejected={refusedAt} feet={body.Bottom} " +
                    $"revised={String.Join(",", revisedStands)}");
                Console.WriteLine($"PASS field sites slit rejected exact stand {brokenStand} at frame {refusedAt}; " +
                    $"after an unrelated edit, different stances {String.Join(",", revisedStands)} led to a wet float and a native Bass in the same pond.");

                ClearTask();
                var openingChange = new Rectangle(83, floor - 5, 3, 5);
                Fill(openingChange, -1);
                Call(memory, "Mark", openingChange, true);
                PutBody(human, null, 82);
                PutBody(body, actor, 82);
                var continuous = Finish(Start("在沙漠水池一直钓", desert, "fish"), 2600);
                var firstWet = NativeCompanionFishingLineChecks.WetBobber(body);
                var firstActivity = GetOptional(actor, "Fishing");
                Require(continuous.State == "succeeded" && firstWet != null && firstActivity != null && WetAt(behindWall),
                    "the same shore begins an unbounded commission on a real native wet float");
                var firstStand = ((Vector2)Get(firstActivity, "FeetGoal")).ToTileCoordinates();
                int firstWetKey = (int)firstWet.key;
                for (int x = 83; x <= 85; x++) Main.tile[x, floor - 5] = Solid(TileID.Stone);
                for (int y = floor - 4; y <= floor - 1; y++) Main.tile[85, y] = Solid(TileID.Stone);
                Main.tile[85, floor - 1].halfBrick(true);
                Call(memory, "Mark", openingChange, true);
                bool movedAfterWet = false;
                for (int frame = 0; frame < 5200; frame++)
                {
                    step();
                    var recovered = GetOptional(actor, "Fishing");
                    var current = NativeCompanionFishingLineChecks.WetBobber(body);
                    if (recovered == null || current == null || (int)current.key == firstWetKey || !WetAt(behindWall)) continue;
                    if (((Vector2)Get(recovered, "FeetGoal")).ToTileCoordinates() == firstStand) continue;
                    var owner = GetOptional(actor, "ContinuousSiteFishing");
                    movedAfterWet = owner != null && Equals(Get(Get(owner, "Job"), "Id"), continuous.TaskId);
                    if (movedAfterWet) break;
                }
                Require(movedAfterWet, "closing the opening after an actual wet cast moves the same active commission to a usable stand: first=" +
                    firstStand + " body=" + body.Bottom + " fishing=" + (GetOptional(actor, "Fishing") != null));
                Console.WriteLine("PASS R5 continuous field fishing: blocked first launch after real wet float, moved to another bank and wetted a new float under the same task.");

                RebuildField(400, 230);
                var rejectedSandBank = new Rectangle(91, floor - 1, 10, 9);
                var otherDryBiome = new Rectangle(252, floor - 1, 10, 9);
                Fill(rejectedSandBank, 0);
                Fill(otherDryBiome, 0);
                PutBody(human, null, 85);
                PutBody(body, actor, 86);
                PutBody(sibling, other, 65);
                Index();
                var sandRetry = Start("实际沙量变化后继续原来的钓鱼委托", desert, "fish");
                for (int i = 0; i < 400 && !RememberedSandFailure(); i++) step();
                Require(RememberedSandFailure(), "the first candidate really failed its original scene input");
                Main.tile[350, 179] = Solid(TileID.Stone);
                Call(memory, "Mark", new Rectangle(350, 179, 1, 1), true);
                Index();
                for (int i = 0; i < 8; i++) step();
                Require(RememberedSandFailure(), "an out-of-footprint edit leaves the same candidate's real rejection in place");
                var drySand = new Rectangle(59, 100, 95, 38);
                for (int x = drySand.Left; x < drySand.Right; x++)
                    for (int y = drySand.Top; y < drySand.Bottom; y++) Main.tile[x, y] = Solid(TileID.Sand);
                Call(memory, "Mark", drySand, true);
                Index();
                sandRetry = Finish(sandRetry, 3100);
                Require(sandRetry.State == "succeeded" && body.ZoneDesert && WetAt(rejectedSandBank) && !WetAt(otherDryBiome),
                    "pure sand in the native scene's read footprint reopens the original untouched pond in the same task: " + sandRetry.Detail);
                Console.WriteLine("PASS R5 biome dependency: unrelated edit retained the rejection; dry sand reopened the original pond and confirmed a native wet float.");

                bool RememberedSandFailure()
                {
                    var active = GetOptional(actor, "TaskWork");
                    var execution = active == null ? null : GetOptional(active, "Current");
                    var state = execution == null ? null : GetOptional(execution, "State");
                    return state != null && GetOptional(state, "RecheckCandidates") is IDictionary failures &&
                        failures.Keys.Cast<object>().Any(key => rejectedSandBank.Contains((Point)Get(key, "Item1")));
                }

                RebuildField(450, 230);
                PutBody(human, null, 85);
                PutBody(body, actor, 86);
                PutBody(sibling, other, 89);
                Main.PylonSystem.Pylons.Add(new TeleportPylonInfo
                {
                    PositionInTiles = new Point16(265, floor - 1), TypeOfPylon = TeleportPylonType.Desert
                });
                Index();
                var teamFirst = Start("两名队友同时查一片现场", desert, "fish");
                var secondProfile = (CompanionProfile)Get(other, "Profile");
                var secondIdentity = new CompanionTaskIdentity(secondProfile.OwnerId, secondProfile.Id, identity.WorldSession,
                    (long)Get(other, "Generation"), secondProfile.DataEpoch);
                var secondCriteria = new Dictionary<string, object>(desert) { ["finish"] = "fish" };
                var savedSecondInventory = sibling.inventory[5];
                sibling.inventory[5] = new Item(ItemID.Worm) { stack = 20 };
                try
                {
                    var teamSecond = (CompanionTaskSnapshot)Call(host, "SubmitTask", secondIdentity, "第二名队友现场任务",
                        new[] { new CompanionTaskStep("investigate_site", secondCriteria) }, Anchor(), Guid.NewGuid());
                    for (int i = 0; i < 120 && (!InTransit(actor) || !InTransit(other)); i++) step();
                    Require(teamFirst.State == "accepted" && teamSecond.State == "accepted" && InTransit(actor) && InTransit(other),
                        "both original bodies are moving to an admitted clue before new water evidence");
                    long firstCursor = SiteCursor(actor), secondCursor = SiteCursor(other);
                    var teamPool = new Rectangle(230, floor - 1, 10, 9);
                    Fill(teamPool, 0);
                    Call(memory, "Mark", teamPool, true);
                    Index();
                    try
                    {
                        body.frozen = sibling.frozen = true;
                        Require(body.CCed && sibling.CCed, "both actual moving work bodies currently lose the original search qualification");
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "Update", (ulong)Main.GameUpdateCount);
                        Require(GetOptional(host, "planningActor") == null && firstCursor == SiteCursor(actor) &&
                            secondCursor == SiteCursor(other) && InTransit(actor) && InTransit(other),
                            "zero grants consume zero newly published site pages while both original travels remain live");
                        Console.WriteLine("R6 BUDGET in-transit=2 cc=2 new-sites=0 original-control=2");
                    }
                    finally { body.frozen = sibling.frozen = false; }
                    bool firstRead = false, secondRead = false;
                    for (int frame = 0; frame < 30 && (!firstRead || !secondRead); frame++)
                    {
                        step();
                        long nextFirst = SiteCursor(actor), nextSecond = SiteCursor(other);
                        bool advancedFirst = nextFirst > firstCursor, advancedSecond = nextSecond > secondCursor;
                        Require(!advancedFirst || !advancedSecond, "the published on-route site work has one team consumer per game step");
                        firstRead |= advancedFirst; secondRead |= advancedSecond;
                        firstCursor = nextFirst; secondCursor = nextSecond;
                    }
                    Require(firstRead && secondRead, "both in-transit tasks eventually consume the relevant newly published resource page");
                    Console.WriteLine("PASS R5 team site workload: both live bodies in transit read the newly verified page, with one scouting reader per step.");
                }
                finally
                {
                    sibling.inventory[5] = savedSecondInventory;
                    Call(host, "StopTask", secondProfile.OwnerId, secondProfile.Id, null);
                }

                bool InTransit(object role) => GetOptional(role, "TaskTravel") is object travel && !(bool)Get(travel, "Arrived");
                long SiteCursor(object role)
                {
                    var active = GetOptional(role, "TaskWork");
                    var execution = active == null ? null : GetOptional(active, "Current");
                    var state = execution == null ? null : GetOptional(execution, "State");
                    return state == null ? -1 : (long)Get(Get(state, "Index"), "ChangeSequence");
                }

                // Six different indexed pages offer genuine liquid and only
                // a far seventh page eventually publishes qualifying water.
                RebuildField(600, 160);
                PutBody(human, null, 60); PutBody(body, actor, 61); PutBody(sibling, other, 55);
                int[] wrongPonds = { 78, 128, 178, 228, 278, 328 };
                foreach (int column in wrongPonds) Fill(new Rectangle(column, floor - 2, 2, 1), 0);
                for (int x = 433; x <= 547; x++)
                    for (int y = floor + 1; y < 126; y++)
                        Main.tile[x, y] = Solid(TileID.Sand);
                var laterPool = new Rectangle(482, floor - 1, 8, 9);
                Index();
                var farDesert = Criteria("沙漠", "水", "stand");
                farDesert["radius"] = 470;
                var beforeNewPage = Read(farDesert);
                Require(wrongPonds.All(x => TokenAt(beforeNewPage, x, x + 1) != null) &&
                    TokenAt(beforeNewPage, laterPool.Left, laterPool.Right - 1) == null,
                    "the initial query sees all six independently indexed wrong ponds and no validated seventh pool");
                long originalEpoch = (long)Get(memory, "Epoch");
                long initialPublication = (long)Get(memory, "SitePageVersion");
                var delayed = Start("逐处核对，去真正的沙漠池边", farDesert, "stay");
                Guid delayedId = delayed.TaskId;
                var witnessedWrong = new HashSet<int>();
                bool published = false, pausedLongRoute = false, progressedAfterPause = false;
                Vector2 pausedFeet = default;
                string lastStatus = null;
                void TraceLongSite(int frame, bool final = false)
                {
                    object Opt(object value, string member) => value == null ? null : GetOptional(value, member);
                    var job = Opt(actor, "TaskWork");
                    var work = Opt(Opt(job, "Current"), "State");
                    var chosen = Opt(work, "Chosen");
                    var arrivalSearch = Opt(work, "Arrival");
                    var travel = Opt(actor, "TaskTravel");
                    var route = Opt(navigator, "persistentRoute");
                    string facts = $"candidate={Opt(chosen, "Point")}/{Opt(chosen, "Clue")} missing={Opt(work, "Awaiting")} " +
                        $"arrival={Opt(arrivalSearch, "Next")}/{Opt(arrivalSearch, "Awaiting")} travel={Opt(travel, "Feet")}/{Opt(travel, "Arrived")} " +
                        $"target={Opt(navigator, "persistentGoal")} route={Opt(navigator, "QueryStatus")}/{Opt(route, "CorridorLength")} " +
                        $"action={Opt(navigator, "ActionKind")}/{Opt(navigator, "ActionOutcome")} reason={delayed.Detail}";
                    if (final || frame % 600 == 0 || facts != lastStatus && frame % 60 == 0)
                        Console.WriteLine($"FIELD continual tick={frame} body={body.Bottom}/{body.velocity} wrong={witnessedWrong.Count} {facts}");
                    lastStatus = facts;
                }
                int activeTicks = 0;
                for (; activeTicks < 15000 && delayed.IsActive; activeTicks++)
                {
                    step();
                    delayed = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, delayedId);
                    if (activeTicks % 60 == 0) TraceLongSite(activeTicks);
                    if (!body.ZoneDesert && delayed.Detail.Contains("原版没有判定为沙漠"))
                        foreach (int x in wrongPonds)
                            if (Math.Abs(body.Bottom.X / 16f - x) < 10f) witnessedWrong.Add(x);
                    if (!published && witnessedWrong.Count != 0)
                    {
                        Fill(laterPool, 0);
                        Call(memory, "Mark", laterPool, true);
                        Index();
                        var currentPages = (IDictionary)Get(Get(memory, "live"), "Pages");
                        int id = laterPool.Y / 50 * ((Main.maxTilesX + 49) / 50) + laterPool.X / 50;
                        var publishedCounts = (IDictionary)Get(currentPages[id], "Counts");
                        Require(publishedCounts.Contains(0x20000) && (long)Get(memory, "SitePageVersion") > initialPublication &&
                            (long)Get(memory, "Epoch") == originalEpoch && delayed.IsActive,
                            "actual index publication adds the qualifying pool while the original admitted job and source epoch remain active");
                        published = true;
                    }
                    if (!pausedLongRoute && activeTicks > 1500 && body.Bottom.X > 405 * 16 && delayed.IsActive)
                    {
                        var paused = (CompanionTaskSnapshot)Call(host, "PauseTask", identity, delayedId, true);
                        Require(paused.State == "paused", "the running long native journey is paused through its actual task owner");
                        for (int settledStep = 0; settledStep < 24; settledStep++) step();
                        pausedFeet = body.Bottom;
                        for (int n = 0; n < 1600; n++) NativeQuickItemChecks.BeginWorldStep();
                        step();
                        Require(Vector2.DistanceSquared(pausedFeet, body.Bottom) < 16f * 16f &&
                            ((CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, delayedId)).State == "paused",
                            "wall-clock age across a pause does not consume the route or continue its input");
                        delayed = (CompanionTaskSnapshot)Call(host, "PauseTask", identity, delayedId, false);
                        pausedLongRoute = true;
                    }
                    if (pausedLongRoute && body.Bottom.X > pausedFeet.X + 32f) progressedAfterPause = true;
                }
                TraceLongSite(activeTicks, final: true);
                Require(published && witnessedWrong.Count == wrongPonds.Length && pausedLongRoute && progressedAfterPause &&
                    delayed.TaskId == delayedId && delayed.State == "succeeded" && body.ZoneDesert &&
                    Math.Abs(body.Bottom.X / 16f - laterPool.Left) < 12f,
                    "one original goal rejects all six wrong biomes, accepts the newly published farther pool and continues a long real route after pause: " +
                    delayed.State + " " + delayed.Detail + " wrong=" + witnessedWrong.Count + " enteredX=" + body.Bottom.X / 16f +
                    " ticks=" + activeTicks + " paused=" + pausedLongRoute + "/" + progressedAfterPause);

                // Survey a real platform contact, then change the entrance
                // so the old platform remains a valid pose behind a body-
                // sized obstruction. A narrow opening still sees the pool.
                RebuildField(160, 145);
                var savedPool = new Rectangle(73, floor + 1, 9, 9);
                var oldFooting = new Point(69, floor);
                Fill(savedPool, 3);
                for (int x = 67; x <= 84; x++) Main.tile[x, floor] = new Tile();
                for (int x = 68; x <= 70; x++) Main.tile[x, floor] = Solid(TileID.Platforms);
                for (int x = 80; x <= 86; x++) Main.tile[x, floor] = Solid(TileID.Platforms);
                PutBody(human, null, 56); PutBody(body, actor, oldFooting.X); PutBody(sibling, other, 50);
                Index();
                CompanionTaskOutcome recorded = null;
                NativeQuickItemChecks.Until(() =>
                {
                    Call(memory, "Update", (ulong)++memoryTick);
                    recorded = (CompanionTaskOutcome)Call(memory, "SaveSurveyPlace", "shimmer", savedPool.Location,
                        body.Bottom.ToTileCoordinates());
                    return recorded.State != "waiting";
                });
                Require(recorded.State == "succeeded", "the catalog durably retains the originally observed platform: " + recorded.Detail);
                for (int y = floor - 5; y <= floor + 5; y++)
                {
                    Main.tile[67, y] = Solid(TileID.Stone);
                    if (y < floor - 1 || y > floor) Main.tile[71, y] = Solid(TileID.Stone);
                }
                for (int x = 68; x <= 70; x++)
                {
                    Main.tile[x, floor - 5] = Solid(TileID.Stone);
                    Main.tile[x, floor + 5] = Solid(TileID.Stone);
                }
                Call(memory, "Mark", new Rectangle(67, floor - 5, 5, 11), true);
                Index();
                PutBody(body, actor, 88);
                var platformCriteria = Criteria(null, "微光", "stand");
                platformCriteria.Remove("biome");
                var examined = Read(platformCriteria);
                var stored = TokenAt(examined, savedPool.Left, savedPool.Left);
                Require(stored != null && examined.Detail.Contains("共享世界记录"),
                    "the public query locates the surveyed pool with its historical platform pose");
                var platforms = Start("回到已勘验的微光池边", platformCriteria, "stay", stored);
                bool preferredWasOffered = false, alternativeWasOffered = false;
                for (int frame = 0; frame < 3500 && platforms.IsActive; frame++)
                {
                    step();
                    var travel = GetOptional(actor, "TaskTravel");
                    if (travel != null)
                    {
                        Vector2 targetFeet = (Vector2)Get(travel, "Feet");
                        preferredWasOffered |= targetFeet.ToTileCoordinates() == oldFooting;
                        alternativeWasOffered |= preferredWasOffered && targetFeet.X >= 80 * 16;
                        if (frame % 400 == 0 || frame == 3499)
                        {
                            var routeState = Get(navigator, "persistentRoute");
                            var progress = Call(navigator, "ReadTaskProgress", targetFeet);
                            Console.WriteLine($"FIELD platform frame={frame} actor={body.Bottom}/{body.velocity} target={targetFeet} " +
                                $"route={Get(routeState, "Status")}/{Get(routeState, "Generation")}/{Get(routeState, "CorridorLength")} " +
                                $"pending={Get(navigator, "QueryPendingAge")} alternative={Get(routeState, "HasAlternative")} " +
                                $"stage={Get(progress, "StageTarget")} scope={Get(progress, "Scope")} wait={Get(progress, "Waiting")} " +
                                $"action={Get(navigator, "ActionKind")}/{Get(navigator, "ActionOutcome")}");
                        }
                    }
                    platforms = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, platforms.TaskId);
                }
                Require(preferredWasOffered && alternativeWasOffered && platforms.State == "succeeded" &&
                    body.Right.X > 80 * 16 && body.Left.X < 87 * 16 && Math.Abs(body.Bottom.Y - floor * 16) < 2f &&
                    (bool)Get(navigator, "Supported") && !body.wet,
                    "the persisted platform is tried, its unavailable path yields to a different bank, and the real body rests on the second platform: " +
                    platforms.State + " " + platforms.Detail + " preferred=" + preferredWasOffered + " other=" + alternativeWasOffered +
                    " feet=" + body.Bottom);
                Console.WriteLine("PASS field sites: the persisted preferred platform was tried and the body reached real dry support on its alternative.");

                // Both platforms are inside one broad surface at equal
                // elevation. Shifting the native scene rectangle a few tiles
                // crosses its real desert threshold.
                RebuildField(350, 165);
                var wide = new Rectangle(140, floor + 1, 46, 3);
                Fill(wide, 0);
                for (int x = 138; x <= 188; x++) Main.tile[x, floor] = Solid(TileID.Platforms);
                for (int x = 207; x <= 270; x++)
                    for (int y = 90; y < 142; y++) Main.tile[x, y] = Solid(TileID.HallowHardenedSand);
                PutBody(human, null, 150); PutBody(body, actor, 150); PutBody(sibling, other, 109);
                Index();
                var wideCriteria = Criteria("沙漠", "水", "stand");
                wideCriteria["radius"] = 80;
                var samePool = Start("同池同高换至原版沙漠平台", wideCriteria, "stay");
                bool rejectedInterior = false;
                for (int frame = 0; frame < 1800 && samePool.IsActive; frame++)
                {
                    step();
                    samePool = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, samePool.TaskId);
                    rejectedInterior |= !body.ZoneDesert && samePool.Detail.Contains("原版没有判定为沙漠") &&
                        body.Bottom.X >= wide.Left * 16 && body.Bottom.X < wide.Right * 16 && Math.Abs(body.Bottom.Y - floor * 16) < 2f;
                }
                Require(rejectedInterior && samePool.State == "succeeded" && body.ZoneDesert && body.Bottom.X > 150 * 16 + 8 &&
                    body.Bottom.X < wide.Right * 16 && Math.Abs(body.Bottom.Y - floor * 16) < 2f && !body.wet && (bool)Get(navigator, "Supported"),
                    "real same-height interior platform A was not Desert, but a separate stand on the same pool was: " +
                    samePool.State + "/" + samePool.Detail + " A=" + rejectedInterior + " feet=" + body.Bottom);
                Console.WriteLine("PASS field sites: one pool and one elevation, first native scene rejected, another interior platform reaches actual Desert.");

                RebuildField(585, 385);
                const int searchFloor = 275;
                var corner = new Rectangle(74, floor - 1, 4, 1);
                var axial = new Rectangle(452, searchFloor - 1, 6, 1);
                Fill(corner, 0); Fill(axial, 0);
                for (int x = 230; x < 480; x++) Main.tile[x, searchFloor] = Solid(TileID.Stone);
                PutBody(human, null, 275); PutBody(body, actor, 275); PutBody(sibling, other, 255);
                foreach (var player in new[] { human, body, sibling })
                {
                    // This is the synthetic world's initial spawn pose.
                    // Keep vanilla fall tracking at that same elevation.
                    player.Bottom = new Vector2(player.Bottom.X, searchFloor * 16);
                    player.fallStart = player.fallStart2 = player.position.ToTileCoordinates().Y;
                }
                Call(Get(actor, "Behavior"), "PositionChanged", body); Call(Get(other, "Behavior"), "PositionChanged", sibling);
                Index();
                var paging = Criteria(null, "水", "stand");
                paging.Remove("biome"); paging["radius"] = 340;
                var proof = Read(paging);
                Require(TokenAt(proof, corner.Left, corner.Right - 1) != null && TokenAt(proof, axial.Left, axial.Right - 1) != null,
                    "both pools exist in the verified index before starting the ordinary task: " + proof.Detail);
                var nextPage = Start("比较分页中真正最近的水池", paging, "stay");
                Point? firstChoice = null;
                for (int frame = 0; frame < 2900 && nextPage.IsActive; frame++)
                {
                    step();
                    var task = GetOptional(actor, "TaskWork");
                    var current = task == null ? null : GetOptional(task, "Current");
                    var siteWork = current == null ? null : GetOptional(current, "State");
                    var pick = siteWork == null ? null : GetOptional(siteWork, "Chosen");
                    if (!firstChoice.HasValue && pick != null && !(bool)Get(pick, "Clue")) firstChoice = (Point)Get(pick, "Point");
                    nextPage = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, nextPage.TaskId);
                }
                Require(firstChoice.HasValue && axial.Contains(firstChoice.Value) && nextPage.State == "succeeded" &&
                    Math.Abs(body.Bottom.X / 16f - axial.Left) < 12f && Math.Abs(body.Bottom.Y - searchFloor * 16) < 2f,
                    "an earlier-read diagonal pool cannot take precedence over the nearer verified axial pool in a later page: " +
                    nextPage.State + "/" + nextPage.Detail + " first=" + firstChoice + " feet=" + body.Bottom);
                Console.WriteLine("PASS field sites: the first admitted water destination is the nearer later-page axial pool, followed by real arrival.");
                // The focused site route runs the same actual request and
                // native death/catch paths without its unrelated chat suites.
                {
                    RebuildField(250, 230);
                    var catchPool = new Rectangle(90, floor - 1, 11, 9);
                    Fill(catchPool, 0);
                    PutBody(human, null, 85);
                    PutBody(body, actor, 86);
                    PutBody(sibling, other, 65);
                    body.inventory[5] = new Item(ItemID.Worm) { stack = 20 };
                    Index();
                    int spawnX = Main.spawnTileX, spawnY = Main.spawnTileY;
                    var fishingLine = body.armor[4];
                    try
                    {
                        Main.spawnTileX = 86;
                        Main.spawnTileY = floor;
                        body.armor[4] = new Item(ItemID.HighTestFishingLine);
                        NativeCompanionFieldChatChecks.CheckFishingProgressAfterDeath(host, body, step, catchPool);
                    }
                    finally
                    {
                        body.armor[4] = fishingLine;
                        Main.spawnTileX = spawnX;
                        Main.spawnTileY = spawnY;
                    }
                }
            }
            finally
            {
                ClearTask();
                world.UniqueId = oldWorldId;
                Main.tile = tiles; Main.Map = map;
                Main.maxTilesX = oldWidth; Main.maxTilesY = oldHeight; Main.rightWorld = right; Main.bottomWorld = bottom;
                Main.PylonSystem = pylonSystem;
                Array.Copy(items, body.inventory, items.Length);
                Array.Copy(voidItems, body.bank4.item, voidItems.Length);
                human.Bottom = feet[0]; body.Bottom = feet[1]; sibling.Bottom = feet[2];
                human.velocity = velocities[0]; body.velocity = velocities[1]; sibling.velocity = velocities[2];
                Call(Get(actor, "Behavior"), "PositionChanged", body); Call(Get(other, "Behavior"), "PositionChanged", sibling);
            }
        }

        private static Tile Solid(int type)
        { var tile = new Tile { type = (ushort)type }; tile.active(true); return tile; }
    }
}
