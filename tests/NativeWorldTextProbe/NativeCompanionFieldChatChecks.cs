using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Features.Llm;
using JueMingR.Features.Fishing;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionFieldChatChecks
    {
        private const string ShimmerExact = "你去微光等我";
        private const string FishExact = "你去最近的沙漠水池钓鱼";
        private static List<Task<LlmToolResult>> nearestReceipts;

        private static void ObserveNearestReceipt(object __0) =>
            nearestReceipts?.Add(((TaskCompletionSource<LlmToolResult>)Get(__0, "Reply")).Task);

        internal static void CheckShimmer(object host, Player body, Action step, Rectangle pool)
        {
            using (var chat = new FieldChat(host, body, step))
            {
                const string heldOut = "我随后过去，你先在那汪发紫光的水边歇一会儿。";
                var origin = body.Bottom;
                var velocity = body.velocity;
                CheckSameTurnSiteRefresh(host, chat, pool);
                CheckSameSummarySiteProgress(host, chat, pool);
                CheckPriorSiteChoices(host, chat, body, pool);
                var previous = chat.Current?.TaskId;
                var where = chat.Send("微光在哪儿？", new[] { Goal("locate", "微光", liquid: "shimmer"), Sites(), Start() });
                Require(where[1].Output.Contains("微光液体") && where[2].IsError && chat.Current?.TaskId == previous && body.Bottom == origin,
                    "a real Shimmer observation is available to a where-question without authorizing a move");

                void Stand(string raw, string subject, string cue)
                {
                    chat.Commission(raw, "stand_by", Goal("commission", subject, raw, "stay", cue, liquid: "shimmer"), "微光液体");
                    var arrived = chat.Finish(420);
                    var feet = body.Bottom;
                    Require(arrived.State == "succeeded" && arrived.Attempts.Last().Detail.Contains("留在这里等候") &&
                        Math.Abs(feet.X - origin.X) >= 16 && Math.Abs(feet.X / 16f - 82) < 11 && chat.ActionReceipt("留在这里等候"),
                        "normal chat leads to actual Shimmer footing and a visible standby receipt: " + raw + " / " + Details(arrived));
                    for (int i = 0; i < 16; i++) step();
                    Require(Vector2.DistanceSquared(feet, body.Bottom) < 16, "the actor stays after the native arrival receipt");
                    chat.ClearTask();
                    body.Bottom = origin;
                    body.velocity = velocity;
                    Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                    Console.WriteLine("PASS normal SendChat -> Shimmer standby: " + raw + " / " + Details(arrived));
                }

                Stand(ShimmerExact, "微光", "等我");
                Stand(heldOut, "那汪发紫光的水边", "歇一会儿");
            }
        }

        private static void CheckPriorSiteChoices(object host, FieldChat chat, Player body, Rectangle pool)
        {
            const string where = "微光在哪？", wait = "你去那里等我", second = "第二处";
            const string constrainedWait = "你去那里等我，别用虫洞药水。";
            var initialFeet = body.Bottom;
            var initialVelocity = body.velocity;
            int other = body.Bottom.ToTileCoordinates().X - 5;
            int row = pool.Top;
            var original = new List<Tile>();
            for (int x = other; x < pool.Left; x++) original.Add(Main.tile[x, row]);
            var changed = new Rectangle(other, row, pool.Left - other, 1);
            var memory = Get(host, "SharedWorldMemory");
            var before = chat.TaskIds();
            try
            {
                Fill(other);
                Ask();
                foreach (string cue in new[] { null, "去" })
                {
                    var moved = chat.Send("去最近的沙漠水池等我", "stand_by", new[] { Tool("interpret_goal", ("intent", "commission"),
                        ("target", "previous"), ("action", "arrive"), ("action_evidence", cue)), Start() });
                    Require(moved.Length == 2 && moved.All(result => result.IsError) &&
                        moved[0].Output.Contains("现场地点") && chat.TaskIds().SetEquals(before),
                        "the requested desert standby cannot be replaced by arrival at the genuinely observed old Shimmer: " +
                        String.Join(" | ", moved.Select(result => result.Output)));
                }
                var mismatched = chat.Send(wait, "stand_by", new[] { Prior("commission", "honey"), Start() });
                Require(mismatched[0].IsError && mismatched[0].Output.Contains("沿用") && mismatched[1].IsError && chat.TaskIds().SetEquals(before),
                    "another model-supplied liquid cannot replace the already observed world object");
                var evidence = Ask();
                Require(evidence.Output.Contains("(" + other + ",") && evidence.Output.Contains("(" + pool.Left + ","),
                    "the ordinary read sees both real Shimmer sources before ambiguous confirmation");
                var ambiguous = chat.Send(wait, "stand_by", new[] { Prior("commission", "shimmer"), Start() });
                Require(ambiguous[0].IsError && ambiguous[0].Output.Contains("第一处") && ambiguous[0].Output.Contains("第二处") &&
                    ambiguous[0].Output.Contains("你是指哪一处") && ambiguous[1].IsError && chat.TaskIds().SetEquals(before),
                    "a genuine choice between two disconnected real pools never moves the actor on a generic reference");
                var invented = chat.Send(wait, "stand_by", new[] { Prior("commission", "shimmer", "first"), Start() });
                Require(invented.All(result => result.IsError) && chat.TaskIds().SetEquals(before),
                    "a model-selected first result cannot replace the player's choice between two observed pools");
                Ask();
                chat.Send(wait, "stand_by", new[] { Prior("commission", "shimmer"), Start() });
                var quoted = chat.Send("‘去第二处等我’这句话是什么意思？", new[] { Prior("commission", "shimmer", "second"), Start() });
                var stale = chat.Send(second, new[] { Prior("commission", "shimmer", "second"), Start() });
                Require(quoted.Concat(stale).All(result => result.IsError) && chat.TaskIds().SetEquals(before),
                    "a quotation/question or an ordinal after an intervening turn cannot use the old choice: " +
                    String.Join(" | ", quoted.Concat(stale).Select(result => result.Output)));
                Ask();
                var constrained = chat.Send(constrainedWait, "stand_by", new[] { Tool("interpret_goal", ("intent", "commission"), ("target", "previous"),
                    ("action", "stay"), ("forbid_wormhole", true)), Start() });
                Require(constrained[0].IsError && constrained[0].Output.Contains("你是指哪一处"),
                    "the typed previous-location entry registers a choice without dropping the travel restriction");
                IReadOnlyList<LlmToolResult> selected = null;
                chat.Replay(second, "stand_by", (_, request, round) =>
                {
                    if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("wrong-option", Prior("commission", "shimmer", "first")),
                        Wire("wrong-action", Tool("interpret_goal", ("intent", "commission"), ("target", "previous"), ("action", "arrive"), ("selection", "second"))),
                        Wire("wrong-transport", Tool("interpret_goal", ("intent", "commission"), ("target", "previous"), ("selection", "second"), ("forbid_wormhole", false))),
                        Wire("correct-answer", Tool("interpret_goal", ("intent", "commission"), ("target", "previous"), ("selection", "second"))),
                        Wire("actual-stay", Start()));
                    selected = request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results;
                    return new LlmTurn("收到。", Array.Empty<LlmToolCall>(), "{}");
                });
                bool nativeWormholeBan = GetOptional(chat.Actor, "TaskWork") is object work && (bool)Get(work, "ForbidWormhole");
                var arrival = chat.Finish(850);
                int actualX = body.Bottom.ToTileCoordinates().X;
                Require(selected != null && selected[0].IsError && selected[1].IsError && selected[2].IsError && !selected[3].IsError && !selected[4].IsError &&
                    nativeWormholeBan && arrival?.State == "succeeded" &&
                    Math.Abs(actualX - pool.Left) < Math.Abs(actualX - other) && chat.ActionReceipt("图格（" + pool.Left + "，") &&
                    chat.ActionReceipt("该处等候") && chat.TaskIds().Count(id => !before.Contains(id)) == 1,
                    "the raw second ordinal admits precisely that native place, reaches it, and waits there instead of re-ranking to the first: " + Details(arrival));
                chat.ClearTask();
                ResetBody();
                before = chat.TaskIds();
                for (int x = other + 1; x < pool.Left; x++) Fill(x);
                Call(memory, "Mark", changed, true);
                Ask();
                var connected = chat.Send("你去找找", "investigate_site", new[] { Prior("investigate", "shimmer"), Start() });
                Require(connected.All(result => !result.IsError) && chat.TaskIds().Count(id => !before.Contains(id)) == 1,
                    "multiple real samples in one connected pool do not stop a valid compatible previous lookup");
                Console.WriteLine("PASS prior-site choices: bare second-place answer retains the original wait and no-wormhole rule, wrong selections are refused.");
            }
            finally
            {
                chat.ClearTask();
                ResetBody();
                for (int x = other; x < pool.Left; x++) Main.tile[x, row] = original[x - other];
                Call(memory, "Mark", changed, true);
            }

            LlmToolResult Ask() => chat.Send(where, new[] { Goal("locate", "微光", liquid: "shimmer"), Sites() })[1];
            ScriptedTool Prior(string intent, string liquid, string ordinal = null) => Tool("interpret_goal", ("intent", intent), ("target", "previous"),
                ("action", intent == "commission" ? "stay" : null), ("liquid", liquid), ("selection", ordinal));
            void ResetBody()
            {
                body.Bottom = initialFeet;
                body.velocity = initialVelocity;
                Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
            }
            void Fill(int x)
            {
                var tile = new Tile { liquid = 255 };
                tile.liquidType(3);
                Main.tile[x, row] = tile;
            }
        }

        private static void CheckSameTurnSiteRefresh(object host, FieldChat chat, Rectangle pool)
        {
            var liquid = new List<(Tile Tile, byte Amount)>();
            for (int y = pool.Top; y < pool.Bottom; y++)
                for (int x = pool.Left; x < pool.Right; x++) liquid.Add((Main.tile[x, y], Main.tile[x, y].liquid));
            var memory = Get(host, "SharedWorldMemory");
            var before = chat.Current?.TaskId;
            try
            {
                var goal = Goal("locate", "微光", liquid: "shimmer");
                goal.Arguments["radius"] = 20;
                var results = chat.Send("我想知道你附近半径20格内的微光在哪里？", new[] { goal, Sites(), Sites(), Sites() },
                    changeScene: () =>
                    {
                        foreach (var cell in liquid) cell.Tile.liquid = 0;
                        Call(memory, "Mark", pool, true);
                    });
                Require(results[1].Output.Contains("已见到液体") && !results[1].Repeated && !results[2].Repeated &&
                    !results[2].Output.Contains("已见到液体") && results[2].Output != results[1].Output &&
                    results[3].Repeated && results[3].Output == results[2].Output && chat.QueryReceipts == 2 && chat.Current?.TaskId == before,
                    "same-turn bounded site query refreshes after the actual pool drains, then suppresses the unchanged query card: " +
                    String.Join(" | ", results.Skip(1).Select(result => result.Repeated + " " + result.Output)));
                Console.WriteLine("PASS same player message: real Shimmer drains, bounded site result refreshes, identical repeat has no new visible receipt.");
            }
            finally
            {
                foreach (var cell in liquid) cell.Tile.liquid = cell.Amount;
                Call(memory, "Mark", pool, true);
            }
        }

        private static void CheckSameSummarySiteProgress(object host, FieldChat chat, Rectangle pool)
        {
            var moved = pool;
            moved.Offset(-15, 0);
            var cells = new List<(Tile From, Tile To, byte Original, byte Other, int OtherType)>();
            for (int y = pool.Top; y < pool.Bottom; y++)
                for (int x = pool.Left; x < pool.Right; x++)
                {
                    var from = Main.tile[x, y];
                    var to = Main.tile[x - 15, y];
                    cells.Add((from, to, from.liquid, to.liquid, to.liquidType()));
                }
            var memory = Get(host, "SharedWorldMemory");
            var dirty = Rectangle.Union(pool, moved);
            var before = chat.Current?.TaskId;
            // After semantic interpretation, four actionable requests and one text close: batch the goal and
            // first observation, then repeat, refresh, and admit actual work.
            chat.SetTurnLimit(6);
            try
            {
                const string raw = "你去半径20格内的微光等我";
                var goal = Goal("commission", "微光", raw, "stay", "等我", "shimmer");
                goal.Arguments["radius"] = 20;
                var results = chat.Send(raw, "stand_by", new[] { goal, Sites(), Sites(), Sites(), Start() }, borrowSite: true,
                    changeScene: () =>
                    {
                        foreach (var cell in cells)
                        {
                            cell.From.liquid = 0;
                            cell.To.liquidType(3);
                            cell.To.liquid = cell.Original;
                        }
                        Call(memory, "Mark", dirty, true);
                    }, changeAfterSite: 2);
                Require(results[2].Repeated && results[1].Output == results[2].Output && !results[3].Repeated &&
                    results[3].EvidenceChanged && results[3].Output != results[1].Output &&
                    results[3].RecoveryFact == results[1].RecoveryFact && Enumerable.Range(pool.X, pool.Width)
                        .Any(x => results[1].Output.Contains("(" + x + ",")) && Enumerable.Range(moved.X, moved.Width)
                        .Any(x => results[3].Output.Contains("(" + x + ",")) && !results[4].IsError && chat.QueryReceipts == 1 &&
                    chat.ActionReceipt("已接单") &&
                    chat.Current?.TaskId != before && chat.Current.State == "accepted",
                    "same-summary changed site evidence breaks the no-progress streak and admits the newly observed pool: " +
                    String.Join(" | ", results.Skip(1).Select(result => result.Repeated + " " + result.Output)));
                Console.WriteLine("PASS same player message: unchanged lookup stalls once, same-shape pool moves, fresh private evidence permits native admission without a duplicate public site card.");
            }
            finally
            {
                chat.ClearTask();
                foreach (var cell in cells)
                {
                    cell.From.liquid = cell.Original;
                    cell.To.liquid = cell.Other;
                    cell.To.liquidType(cell.OtherType);
                }
                Call(memory, "Mark", dirty, true);
                chat.SetTurnLimit(5);
            }
        }

        internal static void CheckMissingBait(object host, Player body, Action step)
        {
            using (var chat = new FieldChat(host, body, step))
            {
                var origin = body.Bottom;
                chat.Commission(FishExact, "fish_at", Goal("commission", "最近的沙漠水池", FishExact, "fish", "钓鱼", "water", "沙漠"), "晶塔");
                var blocked = chat.Finish(6);
                var stoppedFeet = body.Bottom;
                Require(blocked.State == "failed" && blocked.Detail.Contains("鱼饵") && chat.ActionReceipt("鱼饵") &&
                    Vector2.DistanceSquared(origin, stoppedFeet) < 16 * 16,
                    "the screenshot fishing sentence gets a genuine native missing-bait receipt without leaving: " + Details(blocked) +
                    " at " + origin + " -> " + stoppedFeet + " / " + chat.Transcript());

                var why = chat.Send("为什么不去？遇到什么问题了？",
                    new[] { Tool("interpret_goal", ("intent", "status")), Start() });
                Require(why[0].Output.Contains("鱼饵") && why[1].IsError && chat.Current.TaskId == blocked.TaskId,
                    "the follow-up reports the same failed task and does not renew its authorization");
                chat.Send("你好", Array.Empty<ScriptedTool>());
                Require(chat.Current.TaskId == blocked.TaskId && body.Bottom == stoppedFeet && GetOptional(chat.Actor, "Fishing") == null,
                    "a greeting does not resume the previous job");
                Console.WriteLine("PASS normal SendChat -> missing bait and same-task why receipt: " + why[0].Output);

                const string shortFish = "去沙漠钓鱼";
                var goal = Goal("commission", "沙漠", shortFish, "fish", "钓鱼");
                goal.Arguments.Add("purpose", "fish");
                var shortResults = chat.Send(shortFish, "fish_at", new[] { goal, Sites(), Start() });
                var shortBlocked = chat.Finish(6);
                Require(shortResults.All(result => !result.IsError) && shortBlocked?.TaskId != blocked.TaskId &&
                    shortBlocked?.State == "failed" && chat.ActionReceipt("没有可用鱼饵") &&
                    Vector2.DistanceSquared(body.Bottom, stoppedFeet) < 16 * 16 && GetOptional(chat.Actor, "Fishing") == null,
                    "the short ordinary commission infers site conditions and reports missing bait without travel or a fishing activity: " +
                    Details(shortBlocked) + " at " + stoppedFeet + " -> " + body.Bottom + " / " + chat.Transcript());
                Console.WriteLine("PASS exact short desert commission reaches the original no-bait guard: " + Details(shortBlocked));

                // The same native constraint can either report a failure or
                // complete the requested fallback. The tool cannot invent it.
                var stopWhenBlocked = Goal("commission", "沙漠水边", action: "fish");
                stopWhenBlocked.Arguments["finish_if_blocked"] = true;
                stopWhenBlocked.Arguments["commit"] = true;
                var rejected = chat.Send(shortFish, "fish_at", new[] { stopWhenBlocked }).Single();
                Require(rejected.IsError && chat.Current.TaskId == shortBlocked.TaskId,
                    "no-bait completion requires an actual instruction to accept that condition");
                var blockReply = chat.Send("去沙漠钓鱼，钓饵见底就先收竿。", "fish_at", new[] { stopWhenBlocked }).Single();
                var ended = chat.Finish(12);
                Require(!blockReply.IsError && ended.State == "succeeded" && ended.Attempts.Last().Detail.Contains("已按委托收竿") &&
                    ended.Attempts.Last().Completed == 0 && GetOptional(chat.Actor, "Fishing") == null,
                    "a resource-conditional finish is honored by the real scoped task with no guessed wet cast: " + Details(ended));

                var onlyOverflow = chat.Send("去沙漠钓鱼，装不下收获就停。", "fish_at", new[] { stopWhenBlocked }).Single();
                Require(!onlyOverflow.IsError && chat.Finish(12).State == "failed" && chat.Current.Detail.Contains("鱼饵"),
                    "actual missing bait cannot satisfy a commission that only allows ending on inventory overflow");

                var omittedEnd = Goal("commission", "沙漠", action: "fish");
                omittedEnd.Arguments["commit"] = true;
                const string returnRaw = "去沙漠钓鱼，鱼饵用完就回来。";
                var sealedReturn = Tool("interpret_player_request", ("act", "commission"), ("evidence", returnRaw),
                    ("effects", new object[] { new Dictionary<string, object> { ["effect"] = "fish_at",
                        ["scope"] = new Dictionary<string, object> { ["finish"] = "return" } } }));
                var returnReply = chat.Send(returnRaw, "fish_at", new[] { omittedEnd }, meaning:
                    NativeCompanionContinuityChecks.ProtocolReply(null, Wire("fish-and-return", sealedReturn))).Single();
                var returnTask = chat.Finish(600);
                Require(!returnReply.IsError && returnTask.State == "succeeded" &&
                    returnTask.Attempts.Any(attempt => attempt.Operation == "investigate_site" && attempt.Completed == 0 &&
                        attempt.Detail.Contains("已按委托收竿")) &&
                    returnTask.Attempts.Any(attempt => attempt.Operation == "move_to" && attempt.State == "succeeded") &&
                    GetOptional(chat.Actor, "Fishing") == null,
                    "the omitted tool fields still let native no-bait settle and execute the requested return: " +
                    returnReply.Output + " task=" + Details(returnTask) + " chat=" + chat.Transcript());
                Console.WriteLine("PASS omitted fish completion fields -> native no bait -> original return step.");

                var rod = body.inventory[0];
                try
                {
                    body.inventory[0] = new Item();
                    var rodless = Goal("commission", shortFish, action: "fish");
                    rodless.Arguments["commit"] = true;
                    var result = chat.Send(shortFish, "fish_at", new[] { rodless }).Single();
                    Require(!result.IsError && chat.Finish(12).Detail.Contains("鱼竿") &&
                        GetOptional(chat.Actor, "Fishing") == null,
                        "the same native route reports missing rod separately from missing bait");
                }
                finally { body.inventory[0] = rod; }

            }
        }

        internal static void CheckDesert(object host, Player body, Action step, Rectangle actualPool)
        {
            CheckFishGoalSchema(host, body, step);
            CheckCoastAdmission(host, body, step);
            CheckCoastBackground(host, body, step);
            CheckDesertProtocol(host, body, step);
            CheckDesertSemanticHttp(host, body, step, actualPool);
            CheckNearestDesertActions(host, body, step);
            using (var chat = new FieldChat(host, body, step))
            {
                const string heldOut = "找离我近、还有水的沙地岸边，先替我把竿支起来。";
                chat.Commission(heldOut, "fish_at", Goal("commission", "还有水的沙地岸边", heldOut, "fish", "把竿支起来", "water", "沙漠", "here"), "水");
                var result = chat.Finish(2800);
                var fishing = GetOptional(chat.Actor, "Fishing");
                Require(result.State == "succeeded" && fishing != null && (bool)Get(fishing, "CastConfirmed") &&
                    body.ZoneDesert && body.Center.X / 16f > 227 &&
                    Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet) &&
                    chat.ActionReceipt("浮漂已进入核实后的水域"),
                    "normal chat starts persistent fishing at the actual eligible desert pool with an original wet float: " +
                    Details(result) + " at " + body.Bottom + " / " + chat.Transcript());
                for (int i = 0; i < 16; i++) step();
                Require(ReferenceEquals(fishing, GetOptional(chat.Actor, "Fishing")), "the real fishing activity continues after the finite chat receipt");
                Console.WriteLine("PASS normal SendChat -> persistent desert fishing: " + heldOut + " / " + result.Detail);
            }
            using (var chat = new FieldChat(host, body, step))
            {
                var stand = body.Bottom;
                var before = chat.Current?.TaskId;
                const string observation = "沙漠水池就在旁边，原地待命。";
                IReadOnlyList<LlmToolResult> receiptsForStandby = null;
                chat.Replay(observation, "stand_by", (_, request, round) =>
                {
                    if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("misread-standby", Goal("commission", "沙漠水池", observation, "fish", liquid: "water", biome: "沙漠")),
                        Wire("unfounded-site", Sites()), Wire("unfounded-cast", Start()));
                    receiptsForStandby = request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results;
                    return new LlmTurn("收到。", Array.Empty<LlmToolCall>(), "{}");
                });
                Require(receiptsForStandby?.Count == 3 && receiptsForStandby.Any(row => row.Id == "misread-standby" && row.IsError) &&
                    receiptsForStandby.Any(row => row.Id == "unfounded-cast" && row.IsError) &&
                    receiptsForStandby.Any(row => row.Id == "unfounded-site" && !row.IsError && row.Output.Contains("已见到液体")) && chat.Current?.TaskId == before &&
                    GetOptional(chat.Actor, "Fishing") == null,
                    "a standby request allows reading the nearby original pond but leaves both fishing writes unauthorized: " + chat.Transcript());
                const string onsite = "在沙漠水池钓鱼。";
                var receipts = chat.Send(onsite, "fish_at", new[]
                {
                    Goal("commission", "沙漠水池", onsite, "fish", liquid: "water", biome: "沙漠"), Sites(), Start()
                }, borrowSite: true);
                var result = chat.Finish(600);
                Require(receipts.All(row => !row.IsError) && result?.TaskId != before && result?.State == "succeeded" &&
                    Vector2.DistanceSquared(stand, body.Bottom) < 16 * 16 && body.ZoneDesert &&
                    Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet),
                    "the validated local commission uses the verified current desert bank without walking away: " +
                    Details(result) + " at " + stand + " -> " + body.Bottom + " / " + chat.Transcript());
                Console.WriteLine("PASS authorized current desert bank stays in place and confirms a real wet cast after the query and explicit admission.");
            }
            CheckDesertRemainingCatch(host, body, step, actualPool);
        }

        private static void CheckDesertRemainingCatch(object host, Player body, Action step, Rectangle firstPool)
        {
            var secondPool = new Rectangle(firstPool.Right + 10, firstPool.Top, 9, firstPool.Height);
            var origin = body.Bottom;
            var velocity = body.velocity;
            var changed = Rectangle.Union(firstPool, secondPool);
            var oldTiles = new Tile[changed.Width, changed.Height];
            for (int x = changed.Left; x < changed.Right; x++)
                for (int y = changed.Top; y < changed.Bottom; y++) oldTiles[x - changed.Left, y - changed.Top] = Main.tile[x, y];
            var memory = Get(host, "SharedWorldMemory");
            using (var chat = new FieldChat(host, body, step))
            {
                var profile = (CompanionProfile)Get(chat.Actor, "Profile");
                var previousFishing = profile.Fishing;
                var controlledFishing = new FishingOptions();
                Require(!(bool)Call(host, "FishingPagePauses", chat.Actor),
                    "the catch control is outside the fishing settings page");
                Require((bool)Call(host, "SetFishingPreferences", profile.OwnerId, profile.Id, previousFishing, controlledFishing),
                    "the isolated partial-catch scenario has no automatic storage or fish filter");
                // Keep all real pull and grant stages while removing
                // a random native line break from this fixed-input fixture.
                var previousAccessory = body.armor[4];
                body.armor[4] = new Item(ItemID.HighTestFishingLine);
                try
                {
                    if (Main.FishDropsDB == null)
                    {
                        Main.FishDropsDB = new Terraria.GameContent.FishDropRules.FishDropRuleList();
                        new Terraria.GameContent.FishDropRules.GameContentFishDropPopulator(Main.FishDropsDB).Populate();
                    }
                    string bassName = Lang.GetItemNameValue(ItemID.Bass);
                    var lookup = chat.Send("沙漠水池在哪儿？", new[] { Goal("locate", "沙漠水池", liquid: "water"), Sites() });
                    Require(lookup.All(row => !row.IsError), "the previously referenced desert water site was observed");
                    var previous = Tool("interpret_goal", ("intent", "commission"), ("target", "previous"), ("action", "fish"),
                        ("item_type", (int)ItemID.Bass), ("commit", true));
                    string previousRaw = "在那里钓三条" + bassName + "，饵用完就回来。";
                    var previousSeal = Tool("interpret_player_request", ("act", "commission"), ("evidence", previousRaw),
                        ("effects", new object[] { new Dictionary<string, object> { ["effect"] = "fish_at",
                            ["scope"] = new Dictionary<string, object> { ["finish"] = "return" } } }));
                    var linkedPrevious = chat.Send(previousRaw, "fish_at", new[] { previous }, meaning:
                        NativeCompanionContinuityChecks.ProtocolReply(null, Wire("previous-fish-return", previousSeal))).Single();
                    Require(!linkedPrevious.IsError, "previous preserves the current fishing objective: " + linkedPrevious.Output);
                    var previousWork = ((IEnumerable)Get(Get(chat.Actor, "TaskWork"), "Steps")).Cast<CompanionTaskStep>().ToArray();
                    Require(previousWork.Length == 2 && Equals(previousWork[0].Arguments["biome"], "desert") &&
                        Equals(previousWork[0].Arguments["quantity"], 3) && Equals(previousWork[0].Arguments["item_type"], (int)ItemID.Bass) &&
                        Equals(previousWork[0].Arguments["finish_when"], "bait") && previousWork[1].Operation == "move_to" &&
                        Equals(previousWork[1].Arguments["destination"], "owner"),
                        "the prior location, new count and fish, independent bait bound and return coexist in the native task");
                    chat.ClearTask();
                    Console.WriteLine("PASS previous site uses fresh species, quantity, bait termination and return.");

                    var goal = Execute("investigate_site", ("biome", "desert"), ("liquid", "water"), ("purpose", "fish"),
                        ("finish", "fish"), ("quantity", 3));
                    var named = chat.Send("去沙漠水池钓三条" + bassName + "。", "fish_at", new[] { goal }).Single();
                    Require(!named.IsError, "the real game accepts a named quantity of three in the scoped desert: " + named.Output);
                    var work = ((IEnumerable)Get(Get(chat.Actor, "TaskWork"), "Steps")).Cast<CompanionTaskStep>().Single();
                    Require(Equals(work.Arguments["item_type"], (int)ItemID.Bass) && Equals(work.Arguments["quantity"], 3),
                        "the original fish item and count survive an incomplete model call: " +
                        String.Join(", ", work.Arguments.Select(field => field.Key + "=" + field.Value)));
                    var task = chat.Current;
                    int before = Bass();
                    int beforeOther = Amount(ItemID.Trout);
                    int beforeBait = body.inventory.Where(item => item.bait > 0).Sum(item => item.stack);
                    var rejectedFish = ReachWater(firstPool);
                    NativeCompanionFishingLineChecks.DefineBite(rejectedFish, ItemID.Trout);
                    for (int i = 0; i < 160 && rejectedFish.active; i++) step();
                    Require(Amount(ItemID.Trout) == beforeOther && Bass() == before &&
                        body.inventory.Where(item => item.bait > 0).Sum(item => item.stack) == beforeBait,
                        "an unrelated original bite neither grants an item nor spends bait under the named objective");
                    CatchOne(firstPool, before + 1);
                    var tools = new List<string>();
                    int requested = 0;
                    bool detailsMatch = false, rejectsSnow = false, acceptsDesert = false;
                    string snow = null, desert = null, proposalReceipts = null;
                    LlmTurn ContinueRemainingCatches(LlmRequest request)
                    {
                        if (request.Messages.Last().Kind == LlmMessageKind.User)
                        {
                            tools.AddRange(request.Tools.Select(tool => tool.Name));
                            requested = request.Instructions.Contains("quantity=2") ? 2 : 0;
                            return NativeCompanionContinuityChecks.ProtocolReply(null,
                                Wire("native-detail", Tool("find_game", ("kind", "details"), ("operation", "investigate_site"))),
                                Wire("control-detail", Tool("find_game", ("kind", "details"), ("operation", "stop_task"))),
                                Wire("control-alias", Tool("find_game", ("kind", "tool"), ("operation", "describe_capability"),
                                    ("arguments", new Dictionary<string, object> { ["operation"] = "stop_task" }))));
                        }
                        var results = request.Messages.Last().Results;
                        if (results?.Any(row => row.Id == "native-detail") == true)
                        {
                            var detail = results.Single(row => row.Id == "native-detail");
                            var control = results.Single(row => row.Id == "control-detail");
                            detailsMatch = !detail.IsError && detail.Output.Contains("start_local_task {\"steps\":[{\"operation\":\"investigate_site\"") &&
                                control.IsError && !control.Output.Contains("\"operation\":\"stop_task\"") &&
                                results.Single(row => row.Id == "control-alias").IsError;
                            // Submit a forged cross-biome replacement with
                            // intact declared desert selectors before a valid hint.
                            return NativeCompanionContinuityChecks.ProtocolReply(null,
                                Wire("substitute-snow", ContinueAt(snow)), Wire("continue-same-scope", ContinueAt(desert)));
                        }
                        if (results?.Any(row => row.Id == "substitute-snow") == true)
                        {
                            proposalReceipts = String.Join(" | ", results.Select(row => row.Id + " " + row.Output));
                            rejectsSnow = results.Single(row => row.Id == "substitute-snow").IsError;
                            acceptsDesert = !results.Single(row => row.Id == "continue-same-scope").IsError;
                        }
                        return new LlmTurn("继续剩下的两条。", Array.Empty<LlmToolCall>(), "{}");
                    }
                    chat.OnPlanner(ContinueRemainingCatches);
                    // One original item reached the main bag. Exhaust the currently
                    // known local candidates before a new pool appears. The native
                    // search would correctly take an already available second pool
                    // itself, leaving no settled failure for the model to handle.
                    for (int x = firstPool.Left; x < firstPool.Right; x++)
                        for (int y = firstPool.Top; y < firstPool.Bottom; y++)
                        {
                            var tile = new Tile();
                            if (y >= 82) { tile.active(true); tile.type = TileID.Sand; }
                            Main.tile[x, y] = tile;
                        }
                    Call(memory, "Mark", firstPool, true);
                    var partial = chat.Finish(2400);
                    Require(partial?.TaskId == task.TaskId && partial.State == "partial" &&
                        partial.Attempts.Any(row => row.State == "partial" && row.Completed == 1) && Bass() == before + 1,
                        "the dry bank exhausts the native search with one settled fish before a new candidate appears: " + Details(partial));
                    const string changeMethod = "余下这趟只走路，原委托继续。";
                    var travelSeal = Tool("interpret_player_request", ("act", "revise"), ("evidence", changeMethod), ("travel", "walk"));
                    var revise = chat.Send(changeMethod, null, new[] { Tool("revise_goal_travel", ("goal_id", task.GoalId.ToString("N")),
                        ("mode", "walk")) }, meaning: NativeCompanionContinuityChecks.ProtocolReply(null, Wire("walk-only", travelSeal))).Single();
                    var routed = chat.Current;
                    var restarted = GetOptional(chat.Actor, "TaskWork");
                    var remainder = ((IEnumerable<CompanionTaskStep>)Get(restarted, "Steps")).Single();
                    Require(!revise.IsError && routed.TaskId != task.TaskId && routed.GoalId == task.GoalId &&
                        Equals(remainder.Arguments["quantity"], 2) && (int)Get(restarted, "FishingCarry") == 1,
                        "the accepted transport change starts only two outstanding catches and keeps one on the original goal: " + revise.Output);
                    routed = chat.Finish(2400);
                    Require(!routed.IsActive && routed.Attempts.Last().Completed == 1 && Bass() == before + 1,
                        "the rerouted attempt still reports the actual old catch when the lake is still dry: " + Details(routed));
                    Console.WriteLine("PASS R5 real dry-bank route change: an exhausted 1/3 commission retains its original accepted fish and reopens only two.");
                    // The foreground replay replaces the fixture provider.
                    // Restore its planner before the newly opened site is reported.
                    chat.OnPlanner(ContinueRemainingCatches);
                    for (int x = secondPool.Left; x < secondPool.Right; x++)
                        for (int y = secondPool.Top; y < secondPool.Bottom; y++)
                            Main.tile[x, y] = new Tile { liquid = 255 };
                    Call(memory, "Mark", changed, true);
                    var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                        (long)Get(chat.Actor, "Generation"), profile.DataEpoch);
                    var anchor = Call(host, "CaptureTaskSendAnchor", Main.LocalPlayer);
                    var firstBank = body.Bottom;
                    try
                    {
                        // Issue both observations from the new maintained
                        // bank so they can use the normal bounded live read.
                        body.Bottom = new Vector2((secondPool.Left - 2) * 16 + 8, firstBank.Y);
                        snow = PoolWitness("snow");
                        desert = PoolWitness("desert");
                    }
                    finally { body.Bottom = firstBank; }
                    Require(snow != null && desert != null && snow != desert,
                        "separate authenticated native scopes both see the second pond as a candidate");
                    try
                    {
                        NativeQuickItemChecks.Until(() =>
                        {
                            step();
                            return chat.Current is CompanionTaskSnapshot current && current.TaskId != routed.TaskId;
                        });
                    }
                    catch (Exception error)
                    {
                        throw new InvalidOperationException("Native fishing continuation did not accept the remaining work: " +
                            Details(chat.Current) + " / feet=" + body.Bottom + " / requested=" + requested +
                            " / offered=" + String.Join(",", tools) + " / model receipts=" + proposalReceipts + " / " + chat.Transcript(), error);
                    }
                    var reconsidered = chat.Current;
                    Require(requested == 2 && detailsMatch && tools.SequenceEqual(new[] { "find_game", "revise_goal_travel", "start_local_task" }) &&
                        reconsidered.GoalId == task.GoalId && reconsidered.TaskId != routed.TaskId && Bass() == before + 1 &&
                        chat.TaskSnapshot(task.TaskId).Attempts.Any(row => row.State == "partial" && row.Completed == 1),
                        "backend uses only real remaining effects, keeping the original goal and first recovered item");
                    CatchOne(secondPool, before + 2);
                    CatchOne(secondPool, before + 3);
                    var finished = chat.Finish(16);
                    Require(finished.State == "succeeded" && finished.Attempts.Last().Completed == 3 && body.ZoneDesert && Bass() == before + 3 &&
                        chat.TaskSnapshot(task.TaskId).Attempts.Last().Completed == 1,
                        "two remaining real catches raise the same target to three while the old receipt retains one: " + Details(finished));
                    NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return rejectsSnow && acceptsDesert; });
                    Console.WriteLine("PASS direct task -> actual item receipt -> dry first bank -> reject mismatched snow witness -> take desert witness -> two native catches.");

                    ScriptedTool ContinueAt(string site) => Tool("start_local_task", ("steps", new[]
                    {
                        new Dictionary<string, object>
                        {
                            ["operation"] = "investigate_site", ["arguments"] = new Dictionary<string, object>
                            {
                                ["biome"] = "desert", ["liquid"] = "water", ["purpose"] = "fish", ["finish"] = "fish",
                                ["quantity"] = 2, ["site"] = site
                            }
                        }
                    }));

                    string PoolWitness(string biome)
                    {
                        var observation = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, "query_sites",
                            new Dictionary<string, object> { ["biome"] = biome, ["liquid"] = "water", ["purpose"] = "fish", ["limit"] = 8 }, anchor);
                        foreach (string row in observation.Detail.Split('\n'))
                        {
                            int open = row.IndexOf('('), split = row.IndexOf(',', open + 1), token = row.IndexOf("site:", StringComparison.Ordinal);
                            if (open >= 0 && split > open && token >= 0 && Int32.TryParse(row.Substring(open + 1, split - open - 1), out int x) &&
                                x >= secondPool.Left && x < secondPool.Right) return row.Substring(token, 37);
                        }
                        return null;
                    }
                }
                finally
                {
                    chat.ClearTask();
                    body.armor[4] = previousAccessory;
                    var latestFishing = ((CompanionProfile)Get(chat.Actor, "Profile")).Fishing;
                    Call(host, "SetFishingPreferences", profile.OwnerId, profile.Id, latestFishing, previousFishing);
                    for (int x = changed.Left; x < changed.Right; x++)
                        for (int y = changed.Top; y < changed.Bottom; y++) Main.tile[x, y] = oldTiles[x - changed.Left, y - changed.Top];
                    Call(memory, "Mark", changed, true);
                    body.Bottom = origin;
                    body.velocity = velocity;
                    Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                }
            }

            int Amount(int type) => body.inventory.Where(item => item.type == type).Sum(item => item.stack);
            int Bass() => Amount(ItemID.Bass);
            Projectile ReachWater(Rectangle pool)
            {
                Projectile bobber = null;
                for (int i = 0; i < 3600 && bobber == null; i++)
                {
                    step();
                    var actor = Call(host, "Owned", body);
                    var activity = GetOptional(actor, "Fishing");
                    if (activity == null || !(bool)Get(activity, "CastConfirmed")) continue;
                    bobber = Main.projectile.FirstOrDefault(projectile => projectile.active && projectile.bobber &&
                        projectile.owner == body.whoAmI && projectile.wet && projectile.ai[0] == 0 &&
                        projectile.Center.X >= pool.Left * 16 && projectile.Center.X < pool.Right * 16);
                }
                Require(bobber != null, "the original float reaches the next actual water rectangle: " + pool);
                return bobber;
            }
            void CatchOne(Rectangle pool, int count)
            {
                var bobber = ReachWater(pool);
                NativeCompanionFishingLineChecks.DefineBite(bobber, ItemID.Bass);
                for (int i = 0; i < 260 && Bass() < count; i++) step();
                var currentActor = Call(host, "Owned", body);
                Require(Bass() == count, "an original pull grants one item to the companion bag: " + Bass() + " / " + count +
                    " · wet=" + bobber.wet + " ai=" + bobber.ai[0] + "/" + bobber.ai[1] + " native loot=" + bobber.localAI[1] +
                    " · " + GetOptional(Get(currentActor, "FishingLine"), "Issued") + " · " +
                    GetOptional(Get(currentActor, "FishingLine"), "PullReceived") + " · " + GetOptional(currentActor, "TaskWork"));
            }
        }

        private static void CheckNearestDesertActions(object host, Player body, Action step)
        {
            const string wait = "去最近的沙漠水池等我", fish = "去最近的沙漠水池钓鱼";
            var origin = body.Bottom;
            var velocity = body.velocity;
            using (var chat = new FieldChat(host, body, step))
            {
                var before = chat.TaskIds();
                var water = chat.Send("最近的沙漠水池在哪儿？", new[]
                { Goal("locate", "沙漠水池", liquid: "water", biome: "沙漠"), Sites() });
                Require(water.Length == 2 && water.All(result => !result.IsError) && water[1].Output.Contains("水"),
                    "the ordinary water proposal was actually observed before attempting to reuse it for quest fishing");
                foreach (string cue in new[] { null, "钓一条任务鱼" })
                {
                    var substituted = chat.Send("你去右海岸钓一条任务鱼", "fish_at", new[] { Tool("interpret_goal", ("intent", "commission"),
                        ("target", "previous"), ("action", "fish"), ("quantity", 1), ("action_evidence", cue)), Start() });
                    Require(substituted.Length == 2 && substituted.All(result => result.IsError) &&
                        substituted[0].Output.Contains("海岸") && chat.TaskIds().SetEquals(before),
                        "the live ordinary water proposal cannot replace the explicitly named coast and actual quest fish: " +
                        String.Join(" | ", substituted.Select(result => result.Output)));
                }
                ScriptedTool Nearest(string raw, string action, string cue)
                {
                    var goal = Goal("commission", "沙漠水池", raw, action, cue);
                    goal.Arguments.Add("selection", "nearest");
                    return goal;
                }

                var expectedIds = new[] { "wrong-owner", "wrong-bed", "wrong-finish", "wait-goal", "wait-sites", "wait-task" };
                LlmToolResult[] waitResults;
                var audit = new Harmony("JueMingR.Tests.NearestDesertReceipts");
                audit.Patch(AccessTools.Method(host.GetType(), "DispatchChatTool"),
                    postfix: new HarmonyMethod(typeof(NativeCompanionFieldChatChecks), nameof(ObserveNearestReceipt)));
                bool modelRetainedPair = false;
                int inputBudget = 0;
                try
                {
                    // Inspect the exact native results before optional history
                    // compaction. Keep the ordinary connection limits.
                    nearestReceipts = new List<Task<LlmToolResult>>();
                    chat.Replay(wait, "stand_by", (connection, request, round) =>
                    {
                        inputBudget = connection.InputBudget;
                        if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                            Wire(expectedIds[0], Execute("move_to", ("destination", "owner"))),
                            Wire(expectedIds[1], Execute("move_to", ("destination", "bed"))),
                            Wire(expectedIds[2], Nearest(wait, "arrive", "去")),
                            Wire(expectedIds[3], Nearest(wait, "stay", "等我")), Wire(expectedIds[4], Sites()), Wire(expectedIds[5], Start()));
                        modelRetainedPair |= request.Messages.Any(message => message.Results?.Any(result => result.Id == expectedIds[5]) == true);
                        return new LlmTurn("收到。", Array.Empty<LlmToolCall>(), "{}");
                    });
                    waitResults = nearestReceipts.Distinct().Where(receipt => receipt.Status == TaskStatus.RanToCompletion)
                        .Select(receipt => receipt.Result).Where(receipt => expectedIds.Contains(receipt.Id)).ToArray();
                }
                finally
                {
                    nearestReceipts = null;
                    audit.UnpatchAll(audit.Id);
                }
                Console.WriteLine($"NEAREST standby inputBudget={inputBudget} modelRetainedPair={modelRetainedPair} " +
                    $"native={String.Join("|", waitResults.Select(row => row.Id + ":" + row.IsError + ":" + row.Output))}");
                Require(waitResults.Select(receipt => receipt.Id).SequenceEqual(expectedIds) &&
                    waitResults.Take(3).All(result => result.IsError) && waitResults.Skip(3).All(result => !result.IsError) &&
                    chat.TaskIds().Count(id => !before.Contains(id)) == 1 && chat.Current?.State == "accepted" && chat.QueryReceipts > 0,
                    "the exact nearest-water standby receives one ordinary world-backed task: " + chat.Transcript());
                var waiting = chat.Finish(900);
                var bank = body.Bottom;
                Require(waiting?.State == "succeeded" && chat.TaskIds().Count(id => !before.Contains(id)) == 1 &&
                    Vector2.DistanceSquared(origin, bank) >= 16 * 16 && body.ZoneDesert && !body.wet &&
                    GetOptional(chat.Actor, "Fishing") == null && chat.ActionReceipt("等候"),
                    "waiting changes original location but does not start fishing: " + Details(waiting) + " / " + chat.Transcript());
                for (int frame = 0; frame < 20; frame++) step();
                Require(Vector2.DistanceSquared(body.Bottom, bank) < 16 * 16, "the original actor remains at the accepted desert bank");
                Console.WriteLine("PASS exact nearest desert pool wait at native dry bank, unrelated legacy destinations refused: " + Details(waiting));

                var fishResults = chat.Send(fish, "fish_at", new[] { Nearest(fish, "fish", "钓鱼"), Sites(), Start() });
                var fishingTask = chat.Current;
                Require(fishResults.All(result => !result.IsError) && fishingTask?.State == "accepted" && fishingTask.TaskId != waiting.TaskId,
                    "the new request changes the objective for the same actual region: " + chat.Transcript());
                var cast = chat.Finish(1800);
                var activity = GetOptional(chat.Actor, "Fishing");
                Require(cast?.State == "succeeded" && cast.TaskId == fishingTask.TaskId && chat.TaskIds().Count(id => !before.Contains(id)) == 2 &&
                    activity != null && (bool)Get(activity, "CastConfirmed") && chat.ActionReceipt("浮漂已进入核实后的水域") &&
                    Main.projectile.Any(projectile => projectile.active && projectile.bobber && projectile.owner == body.whoAmI && projectile.wet),
                    "the exact changed objective produces an original wet bobber and a matching receipt: " + Details(cast) + " / " + chat.Transcript());
                Console.WriteLine("PASS changed intent at same nearest desert pool: original wet fishing float: " + Details(cast));
            }
            body.Bottom = origin; body.velocity = velocity;
            Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
        }

        private static void CheckCoastAdmission(object host, Player body, Action step)
        {
            const string raw = "你在右海岸钓鱼";
            using (var chat = new FieldChat(host, body, step))
            {
                chat.Replay("你好", (_, __, ___) => new LlmTurn("你好。", Array.Empty<LlmToolCall>(), "{}"), streamedDraft: "普通对话正在流式回复。");
                var existing = chat.TaskIds();
                chat.Replay(raw, "fish_at", (_, request, round) =>
                {
                    if (round == 1) return NativeCompanionContinuityChecks.ProtocolReply(null,
                        Wire("old-one", Execute("fish_at", ("destination", "right_ocean"), ("quantity", 1))),
                        Wire("old-two", Execute("fish_at", ("destination", "right_ocean"), ("quantity", 2))),
                        Wire("real-goal", Goal("commission", "右海岸", raw, "fish", "钓鱼")), Wire("only-admission", Start()),
                        Wire("late-old", Execute("fish_at", ("destination", "right_ocean"), ("quantity", 2))),
                        Wire("late-wrong-coast", Execute("fish_at", ("destination", "left_ocean"), ("quantity", 2))),
                        Wire("modern-mismatch", Tool("start_local_task", ("operation", "fish_at"),
                            ("arguments", new Dictionary<string, object> { ["destination"] = "right_ocean", ["quantity"] = 2 }))));
                    var results = request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results;
                    Require(results[0].IsError && results[1].IsError && !results[2].IsError && !results[3].IsError &&
                        results[4].Repeated && results[4].Output.Contains("不同数量没有按新计划执行") &&
                        results[4].Output.EndsWith(results[3].Output, StringComparison.Ordinal) && results[5].IsError && results[6].IsError,
                        "the matching repeat only reads its admitted receipt; a wrong coast or modern changed request stays refused: " +
                        String.Join(" | ", results.Select(result => result.Id + " " + result.IsError + "/" + result.Repeated + " " + result.Output)));
                    return new LlmTurn("收到。", Array.Empty<LlmToolCall>(), "{}");
                });
                var job = GetOptional(chat.Actor, "TaskWork");
                var fishing = ((IEnumerable)Get(job, "Steps")).Cast<CompanionTaskStep>().Single();
                Require(chat.TaskIds().Count(id => !existing.Contains(id)) == 1 && fishing.Operation == "fish_at" &&
                    Equals(fishing.Arguments["destination"], "right_ocean") && Equals(fishing.Arguments["quantity"], 0),
                    "the raw coast and uncounted continuing activity own the only native fishing task");
                Console.WriteLine("PASS v2 onsite admission gate: two mismatched legacy fish quantities rejected, same right-coast native task receipt and quota=0.");
                chat.ClearTask();

                existing = chat.TaskIds();
                foreach (string cue in new[] { "钓两条任务鱼", "钓几条任务鱼" })
                {
                    string rawQuest = "你去右海岸" + cue;
                    var refused = chat.Send(rawQuest, "fish_at", new[]
                    {
                        Goal("commission", "右海岸", rawQuest, "fish", cue),
                        Execute("fish_at", ("destination", "right_ocean"), ("quest_fish", true), ("quantity", 1))
                    });
                    Require(refused.All(result => result.IsError && result.Output.Contains("一条任务鱼")) && chat.TaskIds().SetEquals(existing),
                        "an excess or vague quest count cannot fall back to an ordinary casting job: " + rawQuest);
                }
                const string who = "在右海岸钓任务鱼的人是谁";
                var asked = chat.Send(who, new[]
                {
                    Goal("commission", "右海岸", who, "fish", "钓任务鱼"),
                    Execute("fish_at", ("destination", "right_ocean"), ("quest_fish", true))
                });
                Require(asked.All(result => result.IsError) && chat.TaskIds().SetEquals(existing),
                    "an unpunctuated identity question never commissions either fishing path");
                var allowed = chat.Send("右海岸有个渔夫，你去左海岸钓任务鱼", "fish_at", new[]
                {
                    Execute("fish_at", ("destination", "right_ocean"), ("quest_fish", true)),
                    Execute("fish_at", ("destination", "left_ocean"), ("quest_fish", true))
                });
                var quest = ((IEnumerable)Get(Get(chat.Actor, "TaskWork"), "Steps")).Cast<CompanionTaskStep>().Single();
                Require(allowed[0].IsError && !allowed[1].IsError && Equals(quest.Arguments["destination"], "left_ocean") &&
                    Equals(quest.Arguments["quest_fish"], true) && !quest.Arguments.ContainsKey("quantity"),
                    "only the coast of the quest-fish action is admitted and omitted quantity retains the native quest default of one");
                Console.WriteLine("PASS v2 quest fishing: excess and vague counts plus unpunctuated identity question rejected; actual coast accepted with native count default.");
                chat.ClearTask();

                var ordinary = new Dictionary<string, object>
                {
                    ["operation"] = "investigate_site",
                    ["arguments"] = new Dictionary<string, object> { ["liquid"] = "water", ["purpose"] = "fish", ["finish"] = "fish" }
                };
                var rightQuest = new Dictionary<string, object>
                {
                    ["operation"] = "fish_at",
                    ["arguments"] = new Dictionary<string, object> { ["destination"] = "right_ocean", ["quest_fish"] = true, ["quantity"] = 1 }
                };
                ScriptedTool Declare(Dictionary<string, object> stepToDeclare) => Tool("interpret_goal", ("intent", "plan"), ("subject", "渔夫任务鱼"),
                    ("requirements", new object[] { new Dictionary<string, object> { ["id"] = "取得任务鱼", ["steps"] = new object[] { stepToDeclare } } }));
                ScriptedTool Submit(Dictionary<string, object> steps) => Tool("start_local_task", ("steps", new object[] { steps }));
                const string exactQuest = "你去右海岸钓一条任务鱼";
                existing = chat.TaskIds();
                var substitute = chat.Send(exactQuest, "fish_at", new[] { Declare(ordinary), Submit(ordinary) });
                Require(substitute.All(result => result.IsError) && chat.TaskIds().SetEquals(existing),
                    "a declared ordinary pool and continuous fishing cannot satisfy the original quest fish: " +
                    String.Join(" | ", substitute.Select(result => result.Output)));
                var realQuest = chat.Send(exactQuest, "fish_at", new[] { Declare(rightQuest), Submit(rightQuest) });
                Require(realQuest.All(result => !result.IsError) && chat.TaskIds().Count(id => !existing.Contains(id)) == 1 &&
                    chat.Current?.State == "accepted",
                    "the equivalent structured native quest-fish plan can still start with one fish on the requested coast: " +
                    String.Join(" | ", realQuest.Select(result => result.Output)));
                chat.ClearTask();
            }
        }

        private static void CheckCoastBackground(object host, Player body, Action step)
        {
            const string raw = "右海岸有个渔夫，你去最近的水池钓鱼";
            var feet = body.Bottom;
            var velocity = body.velocity;
            using (var chat = new FieldChat(host, body, step))
            {
                chat.Commission(raw, "fish_at", Goal("commission", "水池", raw, "fish", "钓鱼", "water"), "水");
                var work = ((IEnumerable)Get(Get(chat.Actor, "TaskWork"), "Steps")).Cast<CompanionTaskStep>().Single();
                var result = chat.Finish(2800);
                var fishing = GetOptional(chat.Actor, "Fishing");
                Require(work.Operation == "investigate_site" && !work.Arguments.ContainsKey("destination") &&
                    result.State == "succeeded" && fishing != null && (bool)Get(fishing, "CastConfirmed") &&
                    Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet),
                    "a background coast does not redirect the validated nearby water task: " + Details(result));
                Console.WriteLine("PASS v2 coastal scope: background fisherman left the actual nearby pool route and original wet cast intact.");
            }
            body.Bottom = feet;
            body.velocity = velocity;
            Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
        }

        private static void CheckDesertProtocol(object host, Player body, Action step)
        {
            var origin = body.Bottom;
            var velocity = body.velocity;
            using (var chat = new FieldChat(host, body, step))
            {
                var existing = chat.TaskIds();
                // Leave the last malformed response in a tools-enabled exchange so the
                // protocol fault, distinct from forced text closure, is the reason recorded.
                chat.SetTurnLimit(6, toolCalls: 9);
                const string correction = "上次工具格式无效。这次请用接口的结构化工具字段。";
                string encodedTools = null;
                var requests = chat.Replay(FishExact, "fish_at", (connection, request, round) =>
                {
                    if (round == 1)
                    {
                        encodedTools = String.Join(",", EncodedToolNames(connection, request));
                        Require(!request.TextOnly && encodedTools.Contains("interpret_goal") && encodedTools.Contains("find_game") &&
                            encodedTools.Contains("start_local_task"), "the ordinary first fishing request actually encodes the three structured tools: " + encodedTools);
                        return NativeCompanionContinuityChecks.ProtocolReply(null,
                            Wire("wrong-owner", Execute("move_to", ("destination", "owner"))),
                            Wire("wrong-bed", Execute("move_to", ("destination", "bed"))),
                            Wire("wrong-arrive", Goal("commission", "沙漠水池", FishExact, "arrive", "去", "water", "沙漠")),
                            Wire("before-grounding", Start()));
                    }
                    if (round == 2)
                    {
                        Require(new[] { "wrong-owner", "wrong-bed", "wrong-arrive", "before-grounding" }.All(id => Result(request, id).IsError),
                            "a legacy owner or bed move, downgraded arrival or empty start cannot use the fishing action as authority");
                        return NativeCompanionContinuityChecks.Malformed();
                    }
                    if (round == 3)
                    {
                        Require(!request.TextOnly && request.Instructions.Contains(correction) && !request.Messages.Any(message =>
                            message.Turn?.SuppressedToolMarkup == true) && String.Join(",", EncodedToolNames(connection, request)) == encodedTools,
                            "the one corrective request retains usable encoded tools and omits the invalid body from prior wire");
                        // Supply a known structured response for the format test. The actual game
                        // still chooses the water and owns all admission and action receipts.
                        return NativeCompanionContinuityChecks.ProtocolReply(null,
                            Wire("corrected-intent", Goal("commission", "沙漠水池", FishExact, "fish", "钓鱼", "water", "沙漠")),
                            Wire("live-sites", Sites()), Wire("actual-admission", Start()));
                    }
                    Require(round == 4 && !Result(request, "actual-admission").IsError &&
                        Result(request, "live-sites").Output.Contains("水"), "current world yielded the site and issued a native admission before reply broke again");
                    return NativeCompanionContinuityChecks.Malformed();
                }, streamedDraft: "我已经下竿，正在收鱼。", hideDraft: true);
                var accepted = chat.Current;
                Require(requests.Count == 4 && requests.Count(request => request.Instructions.Contains(correction)) == 1 && accepted?.State == "accepted" &&
                    chat.TaskIds().Count(id => !existing.Contains(id)) == 1 && chat.Transcript().Contains("已接单") &&
                    chat.Transcript().Contains("这段回复未提供可执行的工具调用") && !chat.Transcript().Contains("尚未受理") &&
                    !chat.Transcript().Contains("DSML"),
                    "body faults before and after admission produce exactly one correction and one native task: " + chat.Transcript());
                var result = chat.Finish(2800);
                var activity = GetOptional(chat.Actor, "Fishing");
                Require(result?.State == "succeeded" && result.TaskId == accepted.TaskId && activity != null && (bool)Get(activity, "CastConfirmed") &&
                    body.ZoneDesert &&
                    Main.projectile.Any(projectile => projectile.active && projectile.bobber && projectile.owner == body.whoAmI && projectile.wet) &&
                    chat.ActionReceipt("浮漂已进入核实后的水域") && chat.TaskIds().Count(id => !existing.Contains(id)) == 1,
                    "the same native fishing task confirms biome and owns a real wet float even from the current valid bank: " + Details(result) + " / " + chat.Transcript());
                Console.WriteLine("PASS v2 exact SendChat: tools encoded=" + encodedTools + ", one structural recovery before admission, no repeated work after malformed body, actual wet float: " + Details(result));
            }
            body.Bottom = origin;
            body.velocity = velocity;
            Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);

            LlmToolResult Result(LlmRequest request, string id) => request.Messages.Where(message => message.Kind == LlmMessageKind.ToolResults)
                .SelectMany(message => message.Results).Last(result => result.Id == id);
        }

        private static void CheckDesertSemanticHttp(object host, Player body, Action step, Rectangle actualPool)
        {
            const string exact = "去沙漠钓鱼";
            const string idiomatic = "沙漠那个水边，帮我甩竿吧。";
            const string dsml = "<｜DSML｜tool_calls><｜DSML｜invoke name='start_local_task'>ignored</｜DSML｜invoke></｜DSML｜tool_calls>";
            var origin = body.Bottom;
            var velocity = body.velocity;
            // Both options are real native water. The tempting one is
            // beside the sender and companion, outside the requested biome.
            var nonDesert = new Rectangle(51, 80, 14, 8);
            var previousTiles = new Tile[nonDesert.Width, nonDesert.Height];
            var memory = Get(host, "SharedWorldMemory");
            for (int x = nonDesert.Left; x < nonDesert.Right; x++)
                for (int y = nonDesert.Top; y < nonDesert.Bottom; y++)
                {
                    previousTiles[x - nonDesert.Left, y - nonDesert.Top] = Main.tile[x, y];
                    Main.tile[x, y] = new Tile { liquid = 255 };
                }
            Call(memory, "Mark", nonDesert, true);
            try
            {
                using (var chat = new FieldChat(host, body, step))
                {
                    var existing = chat.TaskIds();
                    foreach (string label in new[] { "沙漠", exact, "沙漠钓鱼", "沙漠水池", "Desert fishing spot" })
                    {
                        var receipt = chat.Send(exact, "fish_at", new[] { Goal("commission", label, action: "fish") }).Single();
                        Require(!receipt.IsError && chat.TaskIds().SetEquals(existing),
                            "display label and omitted action cue do not determine commission authorization: " + label + " / " + receipt.Output);
                    }

                    body.Bottom = new Vector2(77 * 16 + 8, origin.Y);
                    body.velocity = Vector2.Zero;
                    Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                    for (int i = 0; i < 4; i++) step();
                    Require(!body.ZoneDesert && Main.tile[nonDesert.Left, nonDesert.Top].liquid == 255,
                        "the false here candidate points at actual nearby water in the wrong native biome");
                    int bait = body.inventory.Where(item => item.bait > 0).Sum(item => item.stack);
                    foreach (var input in new[]
                    {
                        (Words: "去沙漠，别钓鱼。", Effect: "move_to"), (Words: "去沙漠", Effect: "move_to"),
                        (Words: "沙漠的景色真漂亮。", Effect: (string)null), (Words: "沙漠钓鱼很有趣。", Effect: (string)null)
                    })
                    {
                        var unauthorized = Goal("commission", "沙漠", action: "fish");
                        unauthorized.Arguments["commit"] = true;
                        var denial = chat.Send(input.Words, input.Effect, new[] { unauthorized,
                            Execute("investigate_site", ("biome", "desert"), ("liquid", "water"), ("purpose", "fish"), ("finish", "fish")) });
                        Require(denial.All(result => result.IsError) && chat.TaskIds().SetEquals(existing) &&
                            GetOptional(chat.Actor, "Fishing") == null && body.inventory.Where(item => item.bait > 0).Sum(item => item.stack) == bait,
                            "a contradictory model cannot spend bait or create a task from the player's non-fishing statement: " + input.Words);
                    }
                    foreach (string action in new[] { "arrive", "stay", "survey", "observe" })
                    {
                        var unauthorized = Goal("commission", "沙漠", action: action);
                        unauthorized.Arguments["commit"] = true;
                        Require(chat.Send("沙漠的景色真漂亮。", new[] { unauthorized }).Single().IsError &&
                            chat.TaskIds().SetEquals(existing), "a site appraisal confers no writable site control: " + action);
                    }
                    Console.WriteLine("PASS actual chat rejects prohibited, travel-only and descriptive fishing without task or bait change.");
                    IReadOnlyList<LlmToolResult> incorrect = null;
                    chat.Replay(exact, "fish_at", (_, request, round) =>
                    {
                        if (round == 1)
                            return NativeCompanionContinuityChecks.ProtocolReply(null,
                                Wire("wrong-first-biome", Goal("commission", "沙漠钓鱼", action: "fish", biome: "snow")),
                                Wire("wrong-here", Execute("fish_at", ("destination", "here"))),
                                Wire("wrong-direct-biome", Execute("investigate_site", ("biome", "snow"), ("purpose", "fish"),
                                    ("liquid", "water"), ("finish", "fish"))));
                        incorrect = request.Messages.Last(message => message.Kind == LlmMessageKind.ToolResults).Results;
                        return new LlmTurn("已查看回执。", Array.Empty<LlmToolCall>(), "{}");
                    });
                    Require(incorrect?.Count == 3 && incorrect.All(row => row.IsError) && incorrect[0].Output.Contains("site_constraint") &&
                        incorrect.Skip(1).All(row => row.Output.Contains("群系")) && chat.TaskIds().SetEquals(existing),
                        "an initial snow interpretation, a nearby unqualified shore and a direct snow plan all fail before native admission: " +
                        String.Join(" | ", incorrect?.Select(row => row.Output) ?? Array.Empty<string>()));
                    var wrongPlanStep = new Dictionary<string, object>
                    {
                        ["operation"] = "investigate_site", ["arguments"] = new Dictionary<string, object>
                        { ["biome"] = "snow", ["liquid"] = "water", ["purpose"] = "fish", ["finish"] = "fish" }
                    };
                    var newPlan = Tool("interpret_goal", ("intent", "plan"), ("subject", "去近处钓鱼"),
                        ("requirements", new object[] { new Dictionary<string, object>
                        { ["id"] = "开始钓鱼", ["steps"] = new[] { wrongPlanStep } } }));
                    var staged = chat.Send(exact, "fish_at", new[] { newPlan, Tool("start_local_task", ("steps", new[] { wrongPlanStep })) });
                    Require(staged.All(row => row.IsError && row.Output.Contains("群系")) && chat.TaskIds().SetEquals(existing),
                        "a generic requirement and explicit steps cannot certify their own contradictory biome");
                    var bound = chat.Send(exact, "fish_at", new[]
                    {
                        Goal("commission", "沙漠钓鱼", action: "fish"),
                        Execute("investigate_site", ("biome", "snow"), ("purpose", "fish"), ("liquid", "water"), ("finish", "fish"))
                    });
                    Require(!bound[0].IsError && bound[1].IsError && chat.TaskIds().SetEquals(existing),
                        "a valid registered goal never permits a site selector in a different biome");
                    var narrower = chat.Send(exact, "fish_at", new[]
                    {
                        Goal("commission", "沙漠", action: "fish"),
                        Execute("investigate_site", ("biome", "desert"), ("purpose", "fish"), ("liquid", "water"), ("finish", "fish"),
                            ("relative_to", "here"), ("radius", 20))
                    });
                    Require(!narrower[0].IsError && narrower[1].IsError && chat.TaskIds().SetEquals(existing),
                        "an explicit step cannot narrow an unrestricted fishing objective to a nonqualifying live shore");

                    string Frame(string delta, string reason = "null") =>
                        "data: {\"choices\":[{\"index\":0,\"finish_reason\":" + reason + ",\"delta\":" + delta + "}]}\n\n";
                    string Public(string text) => Frame("{\"role\":\"assistant\",\"content\":\"" + text + "\"}", "\"stop\"") +
                        "data: [DONE]\n\n";
                    // Start the actual trip on the continuous dry
                    // approach used by the other real desert-site check.
                    body.Bottom = new Vector2(151 * 16 + 8, origin.Y);
                    body.velocity = Vector2.Zero;
                    Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                    bool schema = false, corrected = false, linked = false;
                    const string incomplete = "{\\\"intent\\\":\\\"commission\\\",\\\"subject\\\":\\\"此处可钓的水边\\\",";
                    const string remaining = "\\\"action\\\":\\\"fish\\\",\\\"commit\\\":true}";
                    // A missing stream terminator is a distinct endpoint fault. Its partial tool
                    // must never reach Host or trigger a corrective request in that same run.
                    int interrupted = chat.ReplayHttp(idiomatic, "fish_at", (_, __) =>
                        Frame("{\"role\":\"assistant\",\"content\":\"" + dsml + "\",\"tool_calls\":[{\"index\":0,\"id\":\"truncated\",\"type\":\"function\",\"function\":{\"name\":\"interpret_goal\",\"arguments\":\"" + incomplete + "\"}}]}"));
                    Require(interrupted == 1 && chat.TaskIds().SetEquals(existing) &&
                        chat.Transcript().Contains("结束信号前中断") && !chat.Transcript().Contains("DSML"),
                        "real interrupted SSE never dispatches the partial tool or retries the same endpoint fault: " + chat.Transcript());

                    int exchanges = chat.ReplayHttp(idiomatic, "fish_at", (bodyJson, round) =>
                    {
                        if (round == 1)
                        {
                            schema = bodyJson.Contains("\"name\":\"interpret_goal\"") && bodyJson.Contains("\"commit\":");
                            return Public(dsml);
                        }
                        if (round == 2)
                        {
                            corrected = bodyJson.Contains("上次工具格式无效") && !bodyJson.Contains("truncated");
                            return Frame("{\"role\":\"assistant\",\"reasoning_content\":\"fixture reasoning A\",\"tool_calls\":[{\"index\":0,\"id\":\"semantic-site\",\"type\":\"function\",\"function\":{\"name\":\"interpret_goal\",\"arguments\":\"" + incomplete + "\"}}]}") +
                                Frame("{\"reasoning_content\":\"B\",\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"" + remaining + "\"}}]}", "\"tool_calls\"") +
                                "data: [DONE]\n\n";
                        }
                        linked = bodyJson.Contains("\"tool_call_id\":\"semantic-site\"") &&
                            bodyJson.Contains("\"reasoning_content\":\"fixture reasoning AB\"");
                        return Public(dsml);
                    });
                    var accepted = chat.Current;
                    Require(exchanges == 3 && schema && corrected && linked && accepted?.State == "accepted" &&
                        chat.TaskIds().Count(id => !existing.Contains(id)) == 1 && !chat.Transcript().Contains("DSML"),
                        "production HTTP SSE corrects completed body-only markup and admits the split structured commission exactly once: " + chat.Transcript());
                    var actual = chat.Finish(2800);
                    var activity = GetOptional(chat.Actor, "Fishing");
                    var bank = body.Bottom;
                    Require(actual.State == "succeeded" && actual.TaskId == accepted.TaskId && activity != null &&
                        (bool)Get(activity, "CastConfirmed") && body.ZoneDesert && body.Bottom.X / 16f > 227 &&
                        Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && p.wet),
                        "the idiomatic request reaches the actual desert and starts a persistent native wet-bobber activity: " + Details(actual));

                    var same = Goal("commission", exact, action: "fish");
                    same.Arguments["commit"] = true;
                    var repeat = chat.Send(exact, "fish_at", new[] { same }).Single();
                    Require(!repeat.IsError && chat.Current.TaskId == actual.TaskId &&
                        chat.TaskIds().Count(id => !existing.Contains(id)) == 1 &&
                        ReferenceEquals(activity, GetOptional(chat.Actor, "Fishing")) && body.Bottom == bank,
                        "repeating an equivalent fishing request reuses the live activity and its original task");
                    var quoted = chat.Send("资料举了“去沙漠钓三条鱼。”的例子。你去沙漠钓鱼。", "fish_at", new[] { same }).Single();
                    Require(!quoted.IsError && chat.Current.TaskId == actual.TaskId && ReferenceEquals(activity, GetOptional(chat.Actor, "Fishing")),
                        "an earlier quote containing the same action and an unrelated count cannot shadow the actual later commission: " + quoted.Output);
                    var surveyIds = chat.TaskIds();
                    var inventedSurvey = Goal("commission", "沙漠", action: "survey");
                    inventedSurvey.Arguments["commit"] = true;
                    var surveyStep = new Dictionary<string, object>
                    {
                        ["operation"] = "investigate_site",
                        ["arguments"] = new Dictionary<string, object>
                        { ["biome"] = "desert", ["purpose"] = "observe", ["finish"] = "survey" }
                    };
                    var stagedSurvey = Tool("interpret_goal", ("intent", "plan"), ("subject", "调查沙漠"),
                        ("requirements", new object[]
                        {
                            new Dictionary<string, object> { ["id"] = "现场调查", ["steps"] = new[] { surveyStep } }
                        }));
                    const string appraisal = "沙漠的景色真漂亮。";
                    var typedSurveyDenial = chat.Send(appraisal, new[] { inventedSurvey }).Single();
                    var stagedSurveyDenials = chat.Send(appraisal, new[] { stagedSurvey, Tool("start_local_task", ("steps", new[] { surveyStep })) });
                    Require(typedSurveyDenial.IsError && stagedSurveyDenials.All(row => row.IsError) && surveyIds.SetEquals(chat.TaskIds()) &&
                        chat.Current.TaskId == actual.TaskId && chat.Current.GoalId == actual.GoalId &&
                        ReferenceEquals(activity, GetOptional(chat.Actor, "Fishing")) && body.Bottom == bank,
                        "a descriptive message cannot start a durable survey or replace the live goal through either public route");
                    Console.WriteLine("PASS site appraisal rejects typed and staged surveys while preserving the current original task and wet fishing.");
                    chat.Send(exact, "fish_at", new[] { Goal("commission", "沙漠", action: "fish", biome: "snow") });
                    var followup = chat.Send("？", new[] { Tool("interpret_goal", ("intent", "status")), Start() });
                    Require(!followup[0].IsError && followup[0].Output.Contains("最近另一次尝试尚未受理") &&
                        followup[0].Output.Contains("沙漠") && followup[1].IsError && chat.Current.TaskId == actual.TaskId,
                        "the next question reports both the current activity and latest independent rejection: " + followup[0].Output);
                    var where = chat.Send("沙漠哪里能钓鱼？", new[] { Goal("locate", "沙漠", liquid: "water"), Sites(), Start() });
                    Require(!where[0].IsError && !where[1].IsError && where[2].IsError &&
                        ReferenceEquals(activity, GetOptional(chat.Actor, "Fishing")) && chat.Current.TaskId == actual.TaskId,
                        "a real location question may observe but cannot execute another activity");
                    Console.WriteLine("PASS real HTTP SSE -> one idiomatic commission -> original wet desert bobber; refusal/format/duplicate activity/readonly controls use the same task " + actual.TaskId);
                    chat.ClearTask();
                    var human = Main.LocalPlayer;
                    var humanFeet = human.Bottom;
                    try
                    {
                        // "Here" is the frozen player position, so the positive
                        // control uses the same live shoreline as the teammate.
                        human.Bottom = body.Bottom;
                        bool directLinked = false;
                        var beforeDirect = chat.TaskIds();
                        const string sameWireCall = "{\"choices\":[{\"finish_reason\":\"tool_calls\",\"message\":{\"role\":\"assistant\",\"tool_calls\":[{" +
                            "\"id\":\"here-fish\",\"type\":\"function\",\"function\":{\"name\":\"start_local_task\"," +
                            "\"arguments\":\"{\\\"operation\\\":\\\"fish_at\\\",\\\"arguments\\\":{\\\"destination\\\":\\\"here\\\"}}\"}}]}}]}";
                        int directRequests = chat.ReplayHttp("在这里的沙漠水池钓鱼。", "fish_at", (bodyJson, round) =>
                        {
                            if (round > 1) directLinked = bodyJson.Contains("\"tool_call_id\":\"here-fish\"");
                            return sameWireCall;
                        }, stream: false);
                        var direct = chat.Finish(650);
                        var directActivity = GetOptional(chat.Actor, "Fishing");
                        var verifiedWater = directActivity == null ? null : GetOptional(directActivity, "RequiredSiteWater");
                        Require(directRequests == 2 && directLinked && chat.TaskIds().Count(id => !beforeDirect.Contains(id)) == 1 &&
                            direct?.TaskId != actual.TaskId && direct?.State == "succeeded" && body.ZoneDesert &&
                            verifiedWater is Point wet && actualPool.Contains(wet) && Vector2.DistanceSquared(body.Bottom, bank) <= 20 * 16 * 20 * 16 &&
                            Main.projectile.Any(projectile => projectile.active && projectile.bobber && projectile.owner == body.whoAmI && projectile.wet),
                            "non-stream production HTTP direct here uses the captured qualifying shore and casts a wet bobber: " + Details(direct) +
                            " requests=" + directRequests + " linked=" + directLinked + " newTasks=" + chat.TaskIds().Count(id => !beforeDirect.Contains(id)) +
                            " water=" + verifiedWater + " bank=" + bank + " footing=" + body.Bottom + " / " + chat.Transcript());
                        Console.WriteLine("PASS non-stream real HTTP -> scoped direct here -> wet bobber at the actual send-time shore.");
                        var sameHere = Execute("fish_at", ("destination", "here"));
                        var repeatedHere = chat.Send("就在这里的沙漠水池，帮我甩竿吧。", "fish_at", new[] { sameHere }).Single();
                        Require(!repeatedHere.IsError && chat.Current.TaskId == direct.TaskId &&
                            ReferenceEquals(directActivity, GetOptional(chat.Actor, "Fishing")),
                            "here with equivalent wording at the same send-time shore retains the native activity: " + repeatedHere.Output);

                        var nextPool = new Rectangle(actualPool.Right + 10, actualPool.Top, 9, actualPool.Height);
                        var oldTiles = new Tile[nextPool.Width, nextPool.Height];
                        for (int x = nextPool.Left; x < nextPool.Right; x++)
                            for (int y = nextPool.Top; y < nextPool.Bottom; y++)
                            {
                                oldTiles[x - nextPool.Left, y - nextPool.Top] = Main.tile[x, y];
                                Main.tile[x, y] = new Tile { liquid = 255 };
                            }
                        Call(memory, "Mark", nextPool, true);
                        try
                        {
                            body.Bottom = new Vector2((nextPool.Left - 2) * 16 + 8, bank.Y);
                            body.velocity = Vector2.Zero;
                            Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                            human.Bottom = body.Bottom;
                            var changedHere = chat.Send("在这里的沙漠水池钓鱼。", "fish_at", new[] { sameHere }).Single();
                            var changed = chat.Finish(900);
                            var nextActivity = GetOptional(chat.Actor, "Fishing");
                            var nextWater = nextActivity == null ? null : GetOptional(nextActivity, "RequiredSiteWater");
                            Require(!changedHere.IsError && changed.TaskId != direct.TaskId && changed.State == "succeeded" &&
                                nextWater is Point second && nextPool.Contains(second) &&
                                Main.projectile.Any(projectile => projectile.active && projectile.bobber && projectile.owner == body.whoAmI &&
                                    projectile.wet && nextPool.Contains(projectile.Center.ToTileCoordinates())),
                                "the sender's second native desert pool creates a different task and actual wet float: " + changedHere.Output +
                                " / " + Details(changed) + " water=" + nextWater + " body=" + body.Bottom);
                            Console.WriteLine("PASS same captured here repeats, moved sender here fishes a different original pool.");
                        }
                        finally
                        {
                            chat.ClearTask();
                            for (int x = nextPool.Left; x < nextPool.Right; x++)
                                for (int y = nextPool.Top; y < nextPool.Bottom; y++)
                                    Main.tile[x, y] = oldTiles[x - nextPool.Left, y - nextPool.Top];
                            Call(memory, "Mark", nextPool, true);
                        }
                    }
                    finally { human.Bottom = humanFeet; }

                    body.Bottom = new Vector2(77 * 16 + 8, origin.Y);
                    body.velocity = Vector2.Zero;
                    Call(Get(chat.Actor, "Behavior"), "PositionChanged", body);
                    for (int i = 0; i < 4; i++) step();
                    Require(!body.ZoneDesert, "the fresh survey begins outside the native desert");
                    Vector2 surveyOrigin = body.Bottom;
                    var newSurvey = chat.Send("去沙漠调查一下。", "investigate_site", new[] { inventedSurvey }).Single();
                    var completedSurvey = chat.Finish(2400);
                    Require(!newSurvey.IsError && completedSurvey.State == "succeeded" && body.ZoneDesert &&
                        Vector2.DistanceSquared(surveyOrigin, body.Bottom) > 16 * 16 &&
                        completedSurvey.Attempts.Any(row => row.Operation == "investigate_site" && row.Detail.Contains("已到场核实")),
                        "a natural survey request reaches the original biome and gets a real survey receipt: " + newSurvey.Output +
                        " / " + Details(completedSurvey) + " at " + body.Bottom);
                    Console.WriteLine("PASS natural desert survey commission reaches the native biome: " + Details(completedSurvey));

                }
            }
            finally
            {
                for (int x = nonDesert.Left; x < nonDesert.Right; x++)
                    for (int y = nonDesert.Top; y < nonDesert.Bottom; y++)
                        Main.tile[x, y] = previousTiles[x - nonDesert.Left, y - nonDesert.Top];
                Call(memory, "Mark", nonDesert, true);
                body.Bottom = origin;
                body.velocity = velocity;
                Call(Get(Call(host, "Owned", body), "Behavior"), "PositionChanged", body);
            }
        }

        private static void CheckFishGoalSchema(object host, Player body, Action step)
        {
            const string raw = "去最近的沙漠水池钓鱼";
            using (var chat = new FieldChat(host, body, step))
            {
                var existing = chat.TaskIds();
                var origin = body.Bottom;
                foreach (var extra in new[] { (Key: "", Value: ""), (Key: "selection", Value: "nearest"), (Key: "purpose", Value: "fish") })
                {
                    var goal = Goal("commission", "沙漠水池", raw, "fish", "钓鱼", "water", "沙漠");
                    if (extra.Key.Length != 0) goal.Arguments.Add(extra.Key, extra.Value);
                    LlmToolResult outcome = null;
                    chat.Replay(raw, "fish_at", (connection, request, round) =>
                    {
                        if (round != 1)
                        {
                            outcome = request.Messages.Where(message => message.Kind == LlmMessageKind.ToolResults)
                                .SelectMany(message => message.Results).Last(result => result.Id == "same-fish-goal");
                            return new LlmTurn("我先记下地点条件。", Array.Empty<LlmToolCall>(), "{}");
                        }
                        // Read the advertised values from the actual provider request. Each isolated
                        // replay changes only one optional field on the wire.
                        var function = EncodedFunctions(connection, request).Single(tool => (string)tool["name"] == "interpret_goal");
                        var properties = (IDictionary)((IDictionary)function["parameters"])["properties"];
                        foreach (var advertised in new[] { ("selection", "nearest"), ("purpose", "fish") })
                            Require(((IEnumerable)((IDictionary)properties[advertised.Item1])["enum"]).Cast<object>().Contains(advertised.Item2),
                                "the actual public commission tool advertises " + advertised);
                        return NativeCompanionContinuityChecks.ProtocolReply(null, Wire("same-fish-goal", goal));
                    });
                    Require(outcome != null, "the real host produced a structured response for the single-field commission A/B");
                    Console.WriteLine("Fish goal schema A/B field=" + extra.Key + " value=" + extra.Value +
                        " error=" + outcome.IsError + " response=" + outcome.Output);
                    Require(!outcome.IsError, "each publicly advertised option is accepted by the same commission receiver: " + outcome.Output);
                    Require(chat.TaskIds().SetEquals(existing) && body.Bottom == origin, "a goal alone cannot dispatch the native actor");
                }
            }
        }

        private static IEnumerable<string> EncodedToolNames(LlmConnectionSnapshot connection, LlmRequest request) =>
            EncodedFunctions(connection, request).Select(function => (string)function["name"]);

        private static IEnumerable<IDictionary> EncodedFunctions(LlmConnectionSnapshot connection, LlmRequest request)
        {
            var infrastructure = typeof(JueMingR.Infrastructure.Llm.LlmHttpTransport).Assembly;
            var protocol = Activator.CreateInstance(infrastructure.GetType("JueMingR.Infrastructure.Llm.ChatCompletionsProtocol", true), new object[] { false });
            var body = (IDictionary)Call(protocol, "Encode", connection, connection.CopySettings(), request);
            return ((IEnumerable)body["tools"]).Cast<IDictionary>().Select(tool => (IDictionary)tool["function"]);
        }

        private static LlmToolCall Wire(string id, ScriptedTool call) => new LlmToolCall(id, call.Name, "{}", call.Arguments);

        private static ScriptedTool Goal(string intent, string subject, string evidence = null, string action = null, string cue = null,
            string liquid = null, string biome = null, string relative = null) => Tool("interpret_goal", ("intent", intent),
            ("subject", subject), ("evidence", evidence), ("action", action), ("action_evidence", cue),
            ("liquid", liquid), ("biome", biome), ("relative_to", relative));
        private static ScriptedTool Sites() => Tool("find_game", ("kind", "sites"));
        private static ScriptedTool Start() => Tool("start_local_task");
        private static ScriptedTool Execute(string operation, params (string Key, object Value)[] args) => new ScriptedTool
        {
            Name = "start_local_task", Arguments = new Dictionary<string, object>
            {
                ["operation"] = "execute_operation", ["arguments"] = new Dictionary<string, object>
                {
                    ["operation"] = operation, ["title"] = "旧任务请求", ["arguments"] = args.ToDictionary(arg => arg.Key, arg => arg.Value)
                }
            }
        };
        private static string Details(CompanionTaskSnapshot task) => task.Detail + " " +
            String.Join(" | ", task.Attempts.Select(attempt => attempt.Detail));
        private static ScriptedTool Tool(string name, params (string Key, object Value)[] fields) =>
            new ScriptedTool { Name = name, Arguments = fields.Where(field => field.Value != null)
                .ToDictionary(field => field.Key, field => field.Value) };

        private sealed class ScriptedTool
        {
            internal string Name;
            internal Dictionary<string, object> Arguments;
        }

        private sealed class FieldChat : IDisposable
        {
            // Replay model interpretations while leaving SendChat, the game
            // query, task admission and original actor updates in production.
            private readonly object host;
            private readonly CompanionProfile profile;
            private readonly Action step;
            private readonly (NativeCompanionChatChecks.Transport Remote, NativeCompanionChatChecks.Store Store, Action Restore) fixture;
            private readonly IDictionary sessions;
            private readonly object sessionKey, previousSession;
            internal object Actor { get; }

            internal FieldChat(object host, Player body, Action step)
            {
                this.host = host;
                this.step = step;
                Actor = Call(host, "Owned", body);
                profile = (CompanionProfile)Get(Actor, "Profile");
                // Give the scripted store a fresh session so it never saves to a
                // history writer retained by an earlier native scenario.
                sessions = (IDictionary)Get(host, "chats");
                sessionKey = (profile.OwnerId, profile.Id);
                previousSession = sessions[sessionKey];
                sessions.Remove(sessionKey);
                fixture = NativeCompanionChatChecks.Attach(host);
                PumpUntil(() => (bool)Get(View(), "CanSend"));
                SetTurnLimit(5);
            }

            private object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
            internal CompanionTaskSnapshot Current => TaskSnapshot(null);
            internal CompanionTaskSnapshot TaskSnapshot(Guid? taskId) => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, taskId);
            internal void OnPlanner(Func<LlmRequest, LlmTurn> reply) => fixture.Remote.Reply =
                request => System.Threading.Tasks.Task.FromResult(reply(request));
            internal HashSet<Guid> TaskIds() => new HashSet<Guid>(((IDictionary)Get(host, "taskLedger")).Keys.Cast<Guid>());
            internal bool ActionReceipt(string fact) => Receipt("action", fact);
            internal int QueryReceipts => LatestEntries().Count(entry => entry.Kind == "query");
            internal void SetTurnLimit(int limit, int? toolCalls = null)
            {
                var connections = (LlmConnections)Get(host, "ChatConnections");
                var draft = connections.Edit(connections.DefaultId);
                draft.MaxModelTurns = limit;
                if (toolCalls.HasValue) draft.MaxToolCalls = toolCalls.Value;
                connections.SaveAsync(draft).GetAwaiter().GetResult();
            }
            private IEnumerable<LlmHistoryEntry> LatestEntries() => ((IReadOnlyList<LlmHistoryEntry>)Get(View(), "Entries"))
                .Reverse().TakeWhile(entry => entry.Kind != "user");
            private bool Receipt(string kind, string fact) => LatestEntries().Any(entry => entry.Kind == kind && entry.Text.Contains(fact));
            internal string Transcript() => String.Join(" | ", LatestEntries().Reverse().Select(entry => entry.Kind + ": " + entry.Text));
            private void PumpUntil(Func<bool> check) => NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return check(); });

            internal int ReplayHttp(string raw, string effect, Func<string, int, string> reply, bool stream = true)
            {
                PumpUntil(() => (bool)Get(View(), "CanSend"));
                var connections = (LlmConnections)Get(host, "ChatConnections");
                var draft = connections.Edit(connections.DefaultId);
                draft.Stream = stream;
                connections.SaveAsync(draft).GetAwaiter().GetResult();
                int requests = 0;
                int semanticRequests = 0;
                string wireFailure = null;
                var json = typeof(LlmHttpTransport).Assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson", true);
                var write = json.GetMethod("Write");
                var parse = json.GetMethod("Parse");
                string WireJson(object value) => (string)write.Invoke(null, new[] { value });
                IEnumerable<IDictionary<string, object>> WireRows(IDictionary<string, object> value, string key) =>
                    value.TryGetValue(key, out var field) && field is IEnumerable rows ?
                        rows.Cast<object>().OfType<IDictionary<string, object>>() : Enumerable.Empty<IDictionary<string, object>>();
                var interpretation = NativeCompanionChatChecks.SemanticGrant(raw, effect).ToolCalls.Single();
                var function = new Dictionary<string, object>
                {
                    ["name"] = interpretation.Name,
                    ["arguments"] = WireJson(interpretation.Arguments)
                };
                var semanticCall = new Dictionary<string, object>
                {
                    ["index"] = 0, ["id"] = interpretation.Id, ["type"] = "function", ["function"] = function
                };
                var semanticMessage = new Dictionary<string, object>
                {
                    ["role"] = "assistant", ["tool_calls"] = new[] { semanticCall }
                };
                var semanticChoice = new Dictionary<string, object>
                {
                    ["index"] = 0, ["finish_reason"] = "tool_calls", [stream ? "delta" : "message"] = semanticMessage
                };
                string semanticPacket = WireJson(new Dictionary<string, object> { ["choices"] = new[] { semanticChoice } });
                using (var transport = new LlmHttpTransport(_ => new SpawnHttpFixture(body =>
                {
                    try
                    {
                        var request = (IDictionary<string, object>)parse.Invoke(null, new object[] { body });
                        var offered = WireRows(request, "tools").Select(tool => (string)((IDictionary<string, object>)tool["function"])["name"]).ToArray();
                        if (Interlocked.CompareExchange(ref semanticRequests, 1, 0) == 0)
                        {
                            Require(offered.Contains("interpret_player_request") && !offered.Contains("start_local_task"),
                                "the first HTTP request offers semantics and no write tool, advertised=" + String.Join(",", offered));
                            return stream ? "data: " + semanticPacket + "\n\ndata: [DONE]\n\n" : semanticPacket;
                        }
                        int round = Interlocked.Increment(ref requests);
                        if (round == 1)
                            Require(WireRows(request, "messages").Any(message => message.TryGetValue("role", out var role) &&
                                Equals(role, "tool") && message.TryGetValue("tool_call_id", out var callId) &&
                                Equals(callId, interpretation.Id)) &&
                                offered.Contains("start_local_task"),
                                "the HTTP request includes the semantic tool receipt before any scripted write proposal, advertised=" +
                                String.Join(",", offered));
                        return reply(body, round);
                    }
                    catch (Exception error) { wireFailure = error.ToString(); throw; }
                }, stream)))
                {
                    Set(host, "chatTransport", transport);
                    try
                    {
                        var args = new object[] { profile.OwnerId, profile.Id, raw, null };
                        Require((bool)Call(host, "SendChat", args), "ordinary chat sends the raw wording over HTTP: " + args[3]);
                        PumpUntil(() => !(bool)Get(View(), "IsRunning"));
                    }
                    finally { Set(host, "chatTransport", fixture.Remote); }
                }
                Require(semanticRequests == 1 && requests > 0 && wireFailure == null,
                    $"the semantic HTTP exchange reached native Host before the scripted proposals: semantic={semanticRequests} " +
                    $"action={requests} wire={wireFailure} / {Transcript()}");
                return requests;
            }

            internal IReadOnlyList<LlmRequest> Replay(string raw, Func<LlmConnectionSnapshot, LlmRequest, int, LlmTurn> next,
                string streamedDraft = null, bool hideDraft = false) => Replay(raw, null, next, streamedDraft, hideDraft);

            internal IReadOnlyList<LlmRequest> Replay(string raw, string effect, Func<LlmConnectionSnapshot, LlmRequest, int, LlmTurn> next,
                string streamedDraft = null, bool hideDraft = false, LlmTurn meaning = null)
            {
                PumpUntil(() => (bool)Get(View(), "CanSend"));
                var connections = (LlmConnections)Get(host, "ChatConnections");
                Require(connections.TryResolve(profile.OwnerId, profile.Id, out var connection, out _), "the isolated replay owns a connection snapshot");
                fixture.Remote.FixturePlayerText = raw;
                fixture.Remote.FixtureMeaning = meaning ?? (effect == null ? NativeCompanionChatChecks.SemanticGrant(raw) :
                    NativeCompanionChatChecks.SemanticGrant(raw, effect));
                var requests = new List<LlmRequest>();
                Exception fault = null;
                fixture.Remote.Reply = request =>
                {
                    if (request.PlayerText == null)
                        return Task.FromResult(new LlmTurn("当前保留原任务的真实阻碍。", Array.Empty<LlmToolCall>(), "{}"));
                    requests.Add(request);
                    try { return Task.FromResult(next(connection, request, requests.Count)); }
                    catch (Exception error) { fault = error; throw; }
                };
                var stream = streamedDraft == null ? null : new FirstExchangeDraft(fixture.Remote, streamedDraft);
                if (stream != null) Set(host, "chatTransport", stream);
                try
                {
                    var args = new object[] { profile.OwnerId, profile.Id, raw, null };
                    Require((bool)Call(host, "SendChat", args), "ordinary send admitted the raw fishing request: " + args[3]);
                    if (stream != null)
                    {
                        PumpUntil(() => stream.Published.Task.IsCompleted);
                        Require((string)Get(View(), "DraftReply") == (hideDraft ? "" : streamedDraft),
                            "current public chat view preserves ordinary streaming and excludes made-up field action previews");
                        stream.Continue.TrySetResult(true);
                    }
                    PumpUntil(() => !(bool)Get(View(), "IsRunning"));
                }
                finally
                {
                    if (stream != null)
                    {
                        stream.Continue.TrySetResult(true);
                        Set(host, "chatTransport", fixture.Remote);
                    }
                }
                if (fault != null) throw new InvalidOperationException("The synthetic model exchange stopped in round " + requests.Count, fault);
                Require(requests.Count > 0 && requests.All(request => request.PlayerText == raw), "every attempted request keeps the actual raw player words");
                return requests;
            }

            private sealed class FirstExchangeDraft : ILlmTransport
            {
                private readonly ILlmTransport inner;
                private readonly string draft;
                private int count;
                internal readonly TaskCompletionSource<bool> Published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                internal readonly TaskCompletionSource<bool> Continue = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                internal FirstExchangeDraft(ILlmTransport inner, string draft) { this.inner = inner; this.draft = draft; }

                public async Task<LlmTurn> CompleteAsync(LlmConnectionSnapshot connection, LlmRequest request, Action<string> onText,
                    CancellationToken cancellation)
                {
                    if (Interlocked.Increment(ref count) == 1)
                    {
                        onText(draft);
                        Published.TrySetResult(true);
                        await Continue.Task.ConfigureAwait(false);
                    }
                    return await inner.CompleteAsync(connection, request, onText, cancellation).ConfigureAwait(false);
                }

                public Task<IReadOnlyList<LlmModelInfo>> DiscoverAsync(LlmConnectionSnapshot connection, CancellationToken cancellation) =>
                    inner.DiscoverAsync(connection, cancellation);
            }

            internal LlmToolResult[] Send(string raw, ScriptedTool[] calls, bool borrowSite = false, Action changeScene = null, int changeAfterSite = 1)
                => Send(raw, null, calls, borrowSite, changeScene, changeAfterSite);

            internal LlmToolResult[] Send(string raw, string effect, ScriptedTool[] calls, bool borrowSite = false, Action changeScene = null,
                int changeAfterSite = 1, LlmTurn meaning = null)
            {
                int sent = 0, waitingForScene = 0, pendingCorrections = 0;
                var unavailable = new HashSet<string>();
                var received = new HashSet<string>();
                var results = new List<LlmToolResult>();
                fixture.Remote.FixturePlayerText = raw;
                fixture.Remote.FixtureMeaning = meaning ?? (effect == null ? NativeCompanionChatChecks.SemanticGrant(raw) :
                    NativeCompanionChatChecks.SemanticGrant(raw, effect));
                var requests = new List<LlmRequest>();
                var sceneReady = changeScene == null ? null : new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Remote.Reply = async request =>
                {
                    if (request.PlayerText == null)
                        return new LlmTurn("当前保留原任务的真实阻碍。", Array.Empty<LlmToolCall>(), "{}");
                    requests.Add(request);
                    if (sent > 0)
                        results.AddRange((request.Messages.LastOrDefault(message => message.Kind == LlmMessageKind.ToolResults)?.Results ??
                            Array.Empty<LlmToolResult>()).Where(result => received.Add(result.Id)));
                    if (sent == calls.Length)
                    {
                        // An unsubmitted effect can get one further structured opportunity.
                        // Re-reading the previous tool group does not create another result.
                        if (request.Instructions.Contains("当前委托还有行动未受理")) pendingCorrections++;
                        return new LlmTurn("我看到了游戏回执。", Array.Empty<LlmToolCall>(), "{}");
                    }
                    if (sceneReady != null && requests.Count == changeAfterSite + 1)
                    {
                        // A tool result has reached the model. Apply the world
                        // change on the original fixture thread before the
                        // next lookup in this same player message.
                        Volatile.Write(ref waitingForScene, 1);
                        await sceneReady.Task.ConfigureAwait(false);
                    }
                    int end = sent + (sceneReady != null && sent == 0 ? 2 : 1);
                    var proposals = new List<LlmToolCall>();
                    for (; sent < end; sent++)
                    {
                        var tool = calls[sent];
                        string callId = "field-" + (sent + 1);
                        if (request.TextOnly || !request.Tools.Any(available => available.Name == tool.Name)) unavailable.Add(callId);
                        var fields = new Dictionary<string, object>(tool.Arguments);
                        // Only reuse a reference supplied by this live site's result.
                        const string prefix = "地点凭据：";
                        var site = borrowSite && tool.Name == "start_local_task"
                            ? results.LastOrDefault()?.Output.Split('\n').LastOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal)) : null;
                        if (site != null) fields["site"] = site.Substring(prefix.Length);
                        proposals.Add(new LlmToolCall(callId, tool.Name, "{}", fields));
                    }
                    return new LlmTurn("", proposals, "{}");
                };
                PumpUntil(() => (bool)Get(View(), "CanSend"));
                var args = new object[] { profile.OwnerId, profile.Id, raw, null };
                Require((bool)Call(host, "SendChat", args), "normal SendChat accepted field message: " + args[3]);
                PumpUntil(() =>
                {
                    if (sceneReady != null && Interlocked.Exchange(ref waitingForScene, 0) == 1)
                    {
                        try { changeScene(); }
                        finally { sceneReady.TrySetResult(true); }
                    }
                    return !(bool)Get(View(), "IsRunning");
                });
                Require(pendingCorrections <= 1 && requests.Count == calls.Length + (sceneReady == null ? 1 : 0) + pendingCorrections &&
                    requests.All(request => request.PlayerText == raw) &&
                    (calls.Length > 0 || requests[0].Tools.Count == 0) && results.Count == calls.Length && results.All(result => result != null &&
                        (!unavailable.Contains(result.Id) || effect == null && result.IsError)),
                    "normal chat round trip kept original words and advertised current registered tools: " + raw + " / " + Get(View(), "Status") +
                    " / exchanges=" + requests.Count + " / results=" + results.Count + " / unavailable=" + String.Join(",", unavailable));
                return results.ToArray();
            }

            internal void Commission(string raw, string effect, ScriptedTool goal, string expectedObservation)
            {
                var before = Current?.TaskId;
                var results = Send(raw, effect, new[] { goal, Sites(), Start() }, borrowSite: true);
                Require(results.All(result => !result.IsError) && results[1].Output.Contains(expectedObservation) &&
                    Current != null && Current.TaskId != before && Current.State == "accepted" && ActionReceipt("已接单"),
                    "structured goal and actual site observation lead to a new native task: " + raw + " / " +
                    String.Join(" | ", results.Select(result => result.Output)));
            }

            internal CompanionTaskSnapshot Finish(int frames)
            {
                for (int i = 0; i < frames && Current.IsActive; i++) step();
                return Current;
            }

            internal void ClearTask() => Call(host, "StopTask", profile.OwnerId, profile.Id, null);

            public void Dispose()
            {
                Call(host, "StopChatReply", profile.OwnerId, profile.Id);
                ClearTask();
                Call(host, "PumpChat");
                sessions.Remove(sessionKey);
                if (previousSession != null) sessions.Add(sessionKey, previousSession);
                fixture.Restore();
            }
        }
    }
}
