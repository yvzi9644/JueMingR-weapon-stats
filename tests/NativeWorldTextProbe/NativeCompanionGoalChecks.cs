using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using JueMingR.Features.MapMarkers;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Microsoft.Xna.Framework;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionGoalChecks
    {
        internal static void Run(object host, CompanionProfile profile, Player body, Action tick, bool revivalOnly = false)
        {
            var fixture = NativeCompanionChatChecks.Attach(host);
            fixture.Remote.CompatibilityAdapter = false;
            var behavior = profile.Behavior;
            try
            {
                object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
                CompanionTaskSnapshot Card() => (CompanionTaskSnapshot)GetOptional(View(), "Task");
                bool Idle() => !(bool)Get(View(), "IsRunning");
                void Poll(Func<bool> predicate) => NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "PumpChat");
                    return predicate();
                });
                void Send(string text)
                {
                    fixture.Remote.FixturePlayerText = text;
                    fixture.Remote.FixtureMeaning = GoalFixtureMeaning(text);
                    var args = new object[] { profile.OwnerId, profile.Id, text, null };
                    Require((bool)Call(host, "SendChat", args), "public goal chat admitted: " + args[3]);
                }
                Poll(() => (bool)Get(View(), "CanSend"));
                if (revivalOnly)
                {
                    CheckBodyContinuation(host, profile, body, fixture.Remote, tick, Poll, Idle, Card, Send);
                    return;
                }

                LlmToolResult[] replies = null;
                var actions = new[] { Tool("move-details", "find_game", ("kind", "details"), ("operation", "move_to")),
                    Tool("craft-details", "find_game", ("kind", "details"), ("operation", "craft_item")),
                    Tool("task-details", "find_game", ("kind", "details"), ("operation", "get_task")),
                    Tool("wrong-kind", "find_game", ("kind", "tool"), ("operation", "set_behavior")) };
                fixture.Remote.Reply = request =>
                {
                    return Task.FromResult(Reply(request, actions, result => replies = result));
                };
                Send("队友能做哪些事？");
                Poll(Idle);
                Require(replies?.Length == 4 && replies[0].Output.Contains("start_local_task {\"operation\":\"move_to\"") &&
                    replies[1].Output.Contains("start_local_task {\"operation\":\"craft_item\"") &&
                    replies[2].Output.Contains("find_game {\"kind\":\"tool\",\"operation\":\"get_task\"") &&
                    replies[3].IsError && replies[3].Output.Contains("写入"),
                    "discovery and routing use the public operation names and distinguish a wrong category");

                var previous = Card()?.TaskId;
                var coast = Tool("wrong-coast", "start_local_task", ("operation", "move_to"),
                    ("arguments", Args(("destination", "right_ocean"))));
                fixture.Remote.Reply = request =>
                {
                    if (request.Tools.Any(tool => tool.Name == "start_local_task") && request.Messages.Last().Kind == LlmMessageKind.User)
                        CheckPublicProtocolShape(request);
                    return Task.FromResult(Reply(request, new[] { coast }, result => replies = result));
                };
                Send("去左海岸。");
                Poll(Idle);
                Require(replies[0].IsError && Card()?.TaskId == previous, "a direct native operation cannot substitute the opposite coast");
                Send("请解释原话：『去右海岸』。");
                Poll(Idle);
                Require(replies[0].IsError && Card()?.TaskId == previous, "quoted words are not a gameplay commission");

                LlmToolCall CoastGoal(string finish) => Tool("fish-goal", "interpret_goal", ("intent", "commission"), ("subject", "左海岸"),
                    ("action", "fish"), ("quantity", 3), ("finish", finish), ("forbid_wormhole", true));
                const string fishingRequest = "去左海岸钓三条鱼，然后回来，别用虫洞药水。";
                fixture.Remote.Reply = request => Task.FromResult(Reply(request,
                    new[] { CoastGoal("stay"), Tool("start-fish", "start_local_task") }, result => replies = result));
                Send(fishingRequest);
                Poll(Idle);
                Require(replies?.Length == 2 && replies.All(result => result.IsError) && Card()?.TaskId == previous,
                    "a model's stay decision cannot swallow the player's explicit return: " +
                    String.Join(" | ", replies?.Select(reply => reply.IsError + " " + reply.Output) ?? Array.Empty<string>()) +
                    " / " + Card()?.TaskId + " / " + previous);
                fixture.Remote.Reply = request => Task.FromResult(Reply(request, new[] { CoastGoal("return"), Tool("start-fish", "start_local_task") },
                    result => replies = result));
                Send(fishingRequest);
                Poll(Idle);
                var actor = Call(host, "Owned", body);
                object coastalWork = Get(actor, "TaskWork");
                var coastalPlan = ((IEnumerable<CompanionTaskStep>)Get(coastalWork, "Steps")).ToArray();
                Require(replies?.Length == 2 && replies.All(result => !result.IsError) && coastalPlan.Length == 2 &&
                    coastalPlan[0].Operation == "fish_at" && Equals(coastalPlan[0].Arguments["quantity"], 3) &&
                    Equals(coastalPlan[0].Arguments["destination"], "left_ocean") &&
                    coastalPlan[1].Operation == "move_to" && Equals(coastalPlan[1].Arguments["destination"], "owner") &&
                    (bool)Get(coastalWork, "ForbidWormhole"),
                    "the admitted real task keeps the coast, quantity, no-wormhole rule and return leg");
                Require((bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, Card().TaskId), "explicit task stop retires native fishing work");

                var make = Tool("make-direct", "start_local_task", ("operation", "craft_item"),
                    ("arguments", Args(("item_type", (int)ItemID.WoodenSword), ("amount", 1))));
                fixture.Remote.Reply = request => Task.FromResult(Reply(request, new[] { make }, result => replies = result));
                Send("制作一把" + Lang.GetItemNameValue(ItemID.WoodenSword) + "。");
                Poll(Idle);
                Require(replies?.Length == 1 && !replies[0].IsError && Card()?.State == "accepted",
                    "the resource capability from details submits directly to its real native task: " +
                    (replies?.LastOrDefault()?.Output ?? "") + " / " + Card()?.State);
                Require((bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, Card().TaskId), "direct resource admission can be stopped");

                var wait = Args(("operation", "stand_by"));
                var follow = Args(("operation", "follow_owner"));
                var checkLandmark = Args(("operation", "observe_destinations"));
                var left = Args(("operation", "move_to"), ("arguments", Args(("destination", "left_ocean"))));
                var craftThree = Args(("operation", "craft_item"), ("arguments", Args(("item_type", (int)ItemID.Torch), ("amount", 3))));
                LlmToolCall WithAlternative(object[] required, object[] option) => Tool("candidate", "interpret_goal",
                    ("intent", "plan"), ("subject", "完成操作后待命"), ("requirements", new object[]
                    { Args(("id", "到场后待命"), ("steps", required), ("alternatives", new object[] { option })) }));
                void TestPlan(string text, params LlmToolCall[] calls)
                {
                    fixture.Remote.Reply = request => Task.FromResult(Reply(request, calls, result => replies = result));
                    Send(text);
                    Poll(Idle);
                }
                var lastAdmission = Card()?.TaskId;
                LlmToolCall OneRequirement(object required) => Tool("single-requirement", "interpret_goal",
                    ("intent", "plan"), ("subject", "执行明确要求"),
                    ("requirements", new object[] { Args(("id", "完成该动作"), ("steps", new[] { required })) }));
                var incorrectCraft = Args(("operation", "craft_item"), ("arguments", Args(("item_type", (int)ItemID.WoodenSword), ("amount", 1))));
                var correctCraft = Args(("operation", "craft_item"), ("arguments", Args(("item_type", (int)ItemID.Torch), ("amount", 1))));
                var equip = Args(("operation", "equip_item"), ("arguments", Args(("item_type", (int)ItemID.WoodHelmet))));
                TestPlan("不要装备这件盔甲。", OneRequirement(equip));
                Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                    "a negative statement does not authorize an equipment requirement");
                TestPlan("怎么装备这件盔甲？", OneRequirement(equip));
                Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                    "an equipment question does not authorize an equipment requirement");
                var ironHelm = Args(("operation", "equip_item"), ("arguments", Args(("item_type", (int)ItemID.IronHelmet), ("slot", 0))));
                var removeIron = Args(("operation", "unequip_item"), ("arguments", Args(("item_type", (int)ItemID.IronHelmet), ("slot", 0))));
                string ironName = Lang.GetItemNameValue(ItemID.IronHelmet);
                foreach (var wrongEquipment in new[] { equip, removeIron })
                {
                    TestPlan("装上" + ironName + "。", OneRequirement(wrongEquipment));
                    Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                        "equipping a specific native helmet cannot authorize a substituted helmet or removal");
                }
                TestPlan("装上" + ironName + "。", OneRequirement(ironHelm));
                Require(replies?.Single().IsError == false, "the correct equip action and native armor type remain available");
                TestPlan("卸下" + ironName + "。", OneRequirement(removeIron));
                Require(replies?.Single().IsError == false, "the named native unequip action retains the exact typed equipment witness");
                object Loadout(int index) => Args(("operation", "switch_loadout"), ("arguments", Args(("loadout", index))));
                TestPlan("切换到第二组配装。", OneRequirement(Loadout(0)));
                Require(replies?.Single().IsError == true, "switching to a different declared loadout is refused");
                TestPlan("切换到第二组配装。", OneRequirement(Loadout(1)));
                Require(replies?.Single().IsError == false && Card()?.TaskId == lastAdmission,
                    "the exact second native loadout remains available through the public goal path");
                foreach (var wrongCraft in new[] { incorrectCraft, craftThree })
                {
                    TestPlan("制作一支火把。", OneRequirement(wrongCraft));
                    Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                        "a structured plan cannot substitute the native crafting product or exceed the named quantity");
                }
                TestPlan("制作一支火把。", OneRequirement(correctCraft));
                Require(replies?.Single().IsError == false && Card()?.TaskId == lastAdmission,
                    "the same request authorizes the actual native Torch and its requested quantity");
                TestPlan("制作三支火把。", OneRequirement(correctCraft));
                Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                    "a declared full goal cannot quietly finish after only one of the three requested torches");
                TestPlan("去左海岸等我。", WithAlternative(new object[] { left, wait }, new object[] { wait }));
                Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                    "an alternate that finishes waiting here cannot meet the registered left-ocean requirement");
                TestPlan("制作三支火把，然后原地等我。", WithAlternative(new object[] { craftThree, wait }, new object[] { wait }));
                Require(replies?.Single().IsError == true && Card()?.TaskId == lastAdmission,
                    "an alternate cannot discard a quantity-bearing action before its final standby");
                var leftWithObservation = new object[] { checkLandmark, left, wait };
                TestPlan("去左海岸等我。", WithAlternative(new object[] { left, wait }, leftWithObservation),
                    Tool("submit-candidate", "start_local_task", ("steps", leftWithObservation)));
                var matched = (IReadOnlyList<CompanionTaskStep>)Get(Get(actor, "TaskWork"), "Steps");
                Require(replies?.Length == 2 && replies.All(reply => !reply.IsError) && matched.Count == 3 &&
                    matched[0].Operation == "observe_destinations" && Equals(matched[1].Arguments["destination"], "left_ocean"),
                    "a read-only preparation can vary while the accepted request still travels to the required location");
                Require((bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, Card().TaskId), "the accepted route probe can retire before walking");

                LlmToolCall Restricted(object step) => Tool("restrict-wormhole", "interpret_goal", ("intent", "plan"),
                    ("subject", "处理指定物品"), ("forbid_wormhole", true),
                    ("requirements", new object[] { Args(("id", "操作物品"), ("steps", new[] { step })) }));
                var potion = Args(("item_type", (int)ItemID.WormholePotion));
                var spendWormhole = Args(("operation", "use_item"), ("arguments", potion));
                var boundWormhole = Args(("operation", "use_item"),
                    ("arguments", Args(("item_type", (int)ItemID.WoodenSword))), ("each", new object[] { potion }));
                var transferWormhole = Args(("operation", "transfer_item"),
                    ("arguments", Args(("source", "self_inventory"), ("destination", "self_safe"), ("amount", 1))),
                    ("each", new object[] { potion }));
                foreach (var spend in new[] { spendWormhole, boundWormhole })
                {
                    TestPlan("处理一下背包里的虫洞药水，但别用掉。", Restricted(spend));
                    Require(replies?.Single().IsError == true && replies[0].Output.Contains("禁止"),
                        "the restriction checks native integer parameters, including the effective each binding");
                }
                TestPlan("把背包里的虫洞药水移到保险箱，别用掉。", Restricted(transferWormhole),
                    Tool("submit-transfer", "start_local_task", ("steps", new object[] { transferWormhole })));
                Require(replies?.Length == 2 && replies.All(reply => !reply.IsError) && Card()?.State == "accepted",
                    "moving a potion to the companion's own storage remains permissible under the no-use restriction");
                Require((bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, Card().TaskId), "the accepted transfer probe can retire before moving an item");

                var stages = new object[] { Args(("id", "先等"), ("steps", new object[] { wait })),
                    Args(("id", "然后跟随"), ("steps", new object[] { follow })) };
                var declare = Tool("declare", "interpret_goal", ("intent", "plan"), ("subject", "先等再跟随"), ("requirements", stages));
                var first = Tool("start-first", "start_local_task", ("steps", new object[] { wait }));
                var revisedSteps = new object[] { checkLandmark, follow };
                var last = Tool("start-last", "start_local_task", ("steps", revisedSteps));
                bool replanned = false;
                fixture.Remote.Reply = request =>
                {
                    if (request.Messages.Last().Kind == LlmMessageKind.ToolResults) return Task.FromResult(Reply(request, null, result => replies = result));
                    if (request.PlayerText == null)
                    {
                        replanned = request.Instructions.Contains("然后跟随") && request.Instructions.Contains("当前阶段已完成");
                        return Task.FromResult(Calls(last));
                    }
                    return Task.FromResult(Calls(declare, first));
                };
                Send("你先在原地等一下，再跟着我。");
                Poll(Idle);
                var started = Card();
                Require(started?.GoalId != Guid.Empty && started?.State == "accepted", "an ordered goal has a native task identity");
                LlmToolCall Revise(string id, object[] proposal) => Tool("revise-future", "interpret_goal", ("intent", "revise"),
                    ("goal_id", started.GoalId.ToString("N")), ("subject", "修改后续要求"),
                    ("requirements", new object[] { Args(("id", id), ("steps", proposal)) }));
                var revisionReply = fixture.Remote.Reply;
                TestPlan("后续先看一下地标，再跟着我。", Revise("替换整个任务", revisedSteps));
                Require(replies?.Single().IsError == true && Card()?.TaskId == started.TaskId,
                    "a revision cannot replace unnamed future requirements or release admitted work");
                TestPlan("把后续跟随改为先查一下地标，再跟着我。", Revise("然后跟随", new object[] { checkLandmark, wait }));
                Require(replies?.Single().IsError == true && Card()?.TaskId == started.TaskId,
                    "naming a future stage does not let the model delete its unchanged follow requirement");
                TestPlan("把后续跟随改为先查一下地标，再跟着我。", Revise("然后跟随", revisedSteps));
                Require(replies?.Single().IsError == false && Card()?.TaskId == started.TaskId,
                    "a single named future requirement can change while the admitted first stage retains its task identity");
                int plannerRequests = 0;
                var plannerReply = new TaskCompletionSource<LlmTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
                var playerReply = new TaskCompletionSource<LlmTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Remote.Reply = request =>
                {
                    if (request.PlayerText != null) return playerReply.Task;
                    if (request.Messages.Last().Kind == LlmMessageKind.User &&
                        System.Threading.Interlocked.Increment(ref plannerRequests) == 1) return plannerReply.Task;
                    return revisionReply(request);
                };
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return System.Threading.Volatile.Read(ref plannerRequests) == 1;
                });
                Require(Idle(), "after the real first stage, background planning owns a distinct mailbox");
                Send("当前进行到哪里了？");
                Require(!Idle(), "a new question can use the player reply while the next stage waits");
                Call(host, "StopChatReply", profile.OwnerId, profile.Id);
                Require(Idle() && Card()?.TaskId == started.TaskId && Card()?.State == "blocked",
                    "stopping the player reply preserves the same admitted goal and pending stage");
                playerReply.TrySetResult(Calls(Tool("late-player-goal", "interpret_goal", ("intent", "chat"))));
                plannerReply.SetException(new LlmException(LlmFailure.Network, "模拟后台网络回复失败。"));
                Poll(() => Card()?.Detail.Contains("暂时无法确定下一步") == true);
                for (int next = 0; next < 320; next++) tick();
                Require(plannerRequests == 1 && Card()?.TaskId == started.TaskId,
                    "a sent exchange with no decision retains the stage without repeatedly consuming model requests");
                Require((bool)Call(host, "SetChatTaskPaused", profile.OwnerId, profile.Id, started.TaskId, true) &&
                    Card()?.State == "paused" && (bool)Call(host, "SetChatTaskPaused", profile.OwnerId, profile.Id, started.TaskId, false),
                    "explicit task pause and resume can reopen the pending stage at the same native revision");
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    var task = Card();
                    return task?.GoalId == started.GoalId && task.TaskId != started.TaskId && task.State == "succeeded";
                });
                Require(replanned && plannerRequests == 2 && Card().GoalId == started.GoalId &&
                    Card().Attempts.Count(row => row.Operation == "follow_owner" && row.State == "succeeded") == 1,
                    "the resumed native requirement executes once under the original goal");
                Require(Call(host, "RestartChatContext", profile.OwnerId, profile.Id) is bool restarted && restarted &&
                    Card()?.GoalId == started.GoalId, "a new model context retains the current native goal facts");

                var final = new TaskCompletionSource<LlmTurn>(TaskCreationOptions.RunContinuationsAsynchronously);
                bool statusRead = false;
                fixture.Remote.Reply = request =>
                {
                    if (request.Messages.Last().Kind != LlmMessageKind.ToolResults)
                        return Task.FromResult(Calls(Tool("status", "find_game", ("kind", "tool"), ("operation", "get_task"))));
                    statusRead = request.Messages.Last().Results.Single().Output.Contains("succeeded");
                    return final.Task;
                };
                Send("为什么在跟随？");
                Poll(() => statusRead);
                var following = Card();
                Call(host, "StopTask", profile.OwnerId, profile.Id, (Guid?)following.TaskId);
                final.SetResult(new LlmTurn("因为刚才的任务安排了跟随。", Array.Empty<LlmToolCall>(), "{}"));
                Poll(Idle);
                var history = (IReadOnlyList<LlmHistoryEntry>)Get(View(), "Entries");
                Require(Card()?.State == "cancelled" && history.Any(entry => entry.Kind == "action" && entry.Text.Contains("已停止")) &&
                    history.Any(entry => entry.Kind == "assistant" && entry.Text.Contains("因为刚才的任务安排了跟随") && entry.Text.Contains("回复生成时的状态")),
                    "the final explanation survives while the authoritative task card refreshes across delayed model output");
                CheckStageReference(host, body, fixture.Remote, tick, Poll, Idle, Card, Send);
                CheckMaterialWake(body, fixture.Remote, tick, Poll, Idle, Card, Send);
            }
            finally
            {
                Call(host, "SetBehavior", profile.Id, behavior);
                fixture.Restore();
            }
        }

        private static LlmTurn GoalFixtureMeaning(string text)
        {
            switch (text)
            {
                case "去左海岸。":
                case "去跨阶段落脚点。":
                case "先查跨阶段落脚点，再去这个点。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "move_to");
                case "去左海岸钓三条鱼，然后回来，别用虫洞药水。":
                    return SealedEffects(Args(("effect", "fish_at"), ("scope", Args(("quantity", 3)))),
                        Args(("effect", "move_to"), ("scope", Args(("destination", "owner")))));
                case "去左海岸等我。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "move_to", "stand_by");
                case "制作三支火把，然后原地等我。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "craft_item", "stand_by");
                case "制作三支火把，等你的背包有泥土块后原地待命。":
                    return SealedEffects(Args(("effect", "craft_item")), Args(("effect", "stand_by"), ("evidence", text),
                        ("condition", Args(("observation", "has_item"),
                            ("arguments", Args(("item_type", (int)ItemID.DirtBlock))), ("expected", true), ("wait", true)))));
                case "你先在原地等一下，再跟着我。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "stand_by", "follow_owner");
                case "后续先看一下地标，再跟着我。":
                case "把后续跟随改为先查一下地标，再跟着我。":
                    return Calls(Tool("fixture-player-meaning", "interpret_player_request",
                        ("act", "revise"), ("evidence", text), ("effects", Array.Empty<object>())));
                case "切换到第二组配装。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "switch_loadout");
                case "保存附近的世界物质报告。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "query_world_materials");
                case "把背包里的虫洞药水移到保险箱，别用掉。":
                    return NativeCompanionChatChecks.SemanticGrant(text, "transfer_item");
                case "处理一下背包里的虫洞药水，但别用掉。":
                    // Deliberately overbroad interpretation tests the
                    // native reservation's independent prohibition check.
                    return NativeCompanionChatChecks.SemanticGrant(text, "use_item");
                case "不要装备这件盔甲。":
                case "怎么装备这件盔甲？":
                case "请解释原话：『去右海岸』。":
                    return NativeCompanionChatChecks.SemanticGrant(text);
            }
            if (text.StartsWith("制作", StringComparison.Ordinal)) return NativeCompanionChatChecks.SemanticGrant(text, "craft_item");
            if (text.StartsWith("装上", StringComparison.Ordinal)) return NativeCompanionChatChecks.SemanticGrant(text, "equip_item");
            if (text.StartsWith("卸下", StringComparison.Ordinal)) return NativeCompanionChatChecks.SemanticGrant(text, "unequip_item");
            return null;

            LlmTurn SealedEffects(params object[] effects) => Calls(Tool("fixture-player-meaning", "interpret_player_request",
                ("act", "commission"), ("evidence", text), ("effects", effects)));
        }

        internal static void CheckMaterialDiscovery(object host, Player body, NativeCompanionChatChecks.Transport transport, Action tick,
            Action<Func<bool>> poll, Func<bool> idle, Action<string> send)
        {
            LlmToolResult[] replies = null;
            transport.Reply = request => Task.FromResult(Reply(request,
                new[] { Tool("material-details", "find_game", ("kind", "details"), ("operation", "query_world_materials")) },
                results => replies = results));
            send("可以怎么查看世界物质报告？");
            poll(idle);
            string details = replies.Single().Output;
            var read = Example("find_game");
            var write = Example("start_local_task");
            Require(!((IReadOnlyDictionary<string, object>)read.Arguments["arguments"]).ContainsKey("report") &&
                Equals(((IReadOnlyDictionary<string, object>)write.Arguments["arguments"])["report"], true),
                "world material discovery emits a read invocation and an actual report:true write invocation");
            // The isolated world document can open before its material index has finished loading.
            NativeQuickItemChecks.Until(() =>
            {
                tick();
                var current = (CompanionTaskOutcome)Call(host, "QueryWorldMaterials", "tile", (int)TileID.Stone,
                    body.Bottom.ToTileCoordinates(), 12, false);
                return current.State == "succeeded";
            });
            int originalReports = SavedReports();
            transport.Reply = request => Task.FromResult(Reply(request, new[] { read }, results => replies = results));
            send("查一下附近的石块分布。");
            poll(() => { tick(); return idle(); });
            Require(replies?.Length == 1 && !replies[0].IsError && replies[0].Output.Contains("已核实覆盖") &&
                SavedReports() == originalReports,
                "the copied read invocation returns current material coverage and leaves the saved report count unchanged: " + replies?.FirstOrDefault()?.Output);
            transport.Reply = request => Task.FromResult(Reply(request, new[] { write }, results => replies = results));
            const string saveReport = "保存附近的世界物质报告。";
            transport.FixturePlayerText = saveReport;
            transport.FixtureMeaning = GoalFixtureMeaning(saveReport);
            send(saveReport);
            poll(() => { tick(); return idle(); });
            Require(replies?.Length == 1 && !replies[0].IsError && replies[0].Output.StartsWith("succeeded", StringComparison.Ordinal) &&
                replies[0].Output.Contains("世界物质报告") && replies[0].Output.Contains("memory:") &&
                SavedReports() == originalReports + 1,
                "the copied write invocation returns a durable reference and adds one actual world report: " + replies?.FirstOrDefault()?.Output);
            Console.WriteLine("PASS copied material discovery calls use real read and durable report consumers.");

            int SavedReports() => ((CompanionTaskOutcome)Call(host, "FindWorldMemory", null, "report", body.Bottom.ToTileCoordinates(), 8)).Completed;

            LlmToolCall Example(string route)
            {
                string prefix = route + " ";
                int start = details.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
                int end = details.IndexOf('（', start);
                var parse = typeof(LlmHttpTransport).Assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson", true).GetMethod("Parse");
                var fields = (Dictionary<string, object>)parse.Invoke(null, new object[] { details.Substring(start, end - start) });
                var arguments = (Dictionary<string, object>)fields["arguments"];
                arguments.Add("layer", "tile");
                arguments.Add("type", (int)TileID.Stone);
                arguments.Add("radius", 12);
                arguments.Add("reference", "here");
                return new LlmToolCall("copy-" + route, route, "{}", fields);
            }
        }

        private static void CheckStageReference(object host, Player body, NativeCompanionChatChecks.Transport transport, Action tick,
            Action<Func<bool>> poll, Func<bool> idle, Func<CompanionTaskSnapshot> card, Action<string> send)
        {
            var markers = Get(host, "TaskMarkers");
            var tiles = Main.tile;
            var previousFeet = body.Bottom;
            var previousVelocity = body.velocity;
            var actor = Call(host, "Owned", body);
            var marker = new MarkerRecord(Guid.NewGuid().ToString("N"), 71.5, 55, 8, "跨阶段落脚点");
            var distractor = new MarkerRecord(Guid.NewGuid().ToString("N"), 78.5, 55, 8, "附加查询地标");
            Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { marker, distractor }));
            try
            {
                // Use the ordinary task fixture's supported dry corridor. The original
                // fishing scene restores this actor beside a pool and cannot promise a walk.
                Main.tile = (Tile[,])tiles.Clone();
                for (int x = 53; x <= 84; x++)
                    for (int y = 46; y <= 56; y++)
                    {
                        Main.tile[x, y] = new Tile();
                        if (y == 55) NativeToolsChecks.Tile(x, y, TileID.Stone);
                    }
                body.Bottom = new Vector2(62 * 16 + 8, 55 * 16);
                body.velocity = Vector2.Zero;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                var observation = Args(("operation", "observe_destinations"), ("arguments", Args(("filter", marker.Name))));
                var addedObservation = Args(("operation", "observe_destinations"), ("arguments", Args(("filter", distractor.Name))));
                object Move(string reference) => Args(("operation", "move_to"), ("arguments", Args(("destination", "reference"), ("reference", reference))));
                LlmToolCall Submit(string id, object step) => Tool(id, "start_local_task", ("steps", new[] { step }));
                LlmToolCall Declare(params object[] stages) => Tool("declare-references", "interpret_goal", ("intent", "plan"),
                    ("subject", marker.Name), ("requirements", stages));
                object Stage(string id, object step) => Args(("id", id), ("steps", new[] { step }));
                var move = Move("$step.0");
                var future = Move("$step.1");
                LlmToolResult[] replies = null;
                transport.Reply = request => Task.FromResult(Reply(request,
                    new[] { Declare(Stage("引用别的目标结果", move)), Submit("wrong-goal-reference", move) }, result => replies = result));
                var before = card()?.TaskId;
                send("去跨阶段落脚点。");
                poll(idle);
                Require(replies?.Length == 2 && replies[1].IsError && card()?.TaskId == before,
                    "a fresh goal cannot read step zero from a different goal");

                LlmToolResult[] followup = null;
                bool sawMarker = false;
                int modelEvents = 0;
                transport.Reply = request =>
                {
                    if (request.Messages.Last().Kind == LlmMessageKind.ToolResults)
                        return Task.FromResult(Reply(request, null, result => { if (request.PlayerText == null) followup = result; }));
                    if (request.PlayerText != null) return Task.FromResult(Calls(
                        Declare(Stage("核实地标", observation), Stage("前往查到的地标", move)), Submit("observe-first", observation)));
                    System.Threading.Interlocked.Increment(ref modelEvents);
                    sawMarker = request.Instructions.Contains("marker:" + marker.Id);
                    return Task.FromResult(Calls(Submit("future-reference", future), Submit("rewritten-reference", Move("marker:" + Guid.NewGuid().ToString("N"))),
                        Tool("go-to-first-result", "start_local_task", ("steps", new[] { addedObservation, move }))));
                };
                send("先查跨阶段落脚点，再去这个点。");
                poll(idle);
                var first = card();
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return idle() && card()?.TaskId != first.TaskId && GetOptional(actor, "TaskTravel") != null;
                });
                var walking = card();
                ObserveLocalRecovery(body, walking.TaskId, card, tick);
                Require(idle() && System.Threading.Volatile.Read(ref modelEvents) == 1,
                    "the production scheduler retains native route recovery without a second model request");
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    var current = card();
                    return idle() && current?.GoalId == first.GoalId && current.TaskId != first.TaskId &&
                        (current.State == "succeeded" || current.State == "failed");
                });
                var arrived = card();
                Require(sawMarker && followup?.Length == 3 && followup[0].IsError && followup[1].IsError && !followup[2].IsError &&
                    arrived.TaskId == walking.TaskId && arrived.State == "succeeded" && arrived.Attempts.LastOrDefault()?.Operation == "move_to" &&
                    arrived.Attempts.Last().Detail.Contains(marker.Name) && arrived.Attempts.First().Value == "marker:" + distractor.Id,
                    "a new observation returns a different real marker but the second phase consumes the same original goal slot: " +
                    arrived.State + " " + arrived.Detail + " / feet " + body.Bottom +
                    " / " + String.Join(" | ", followup?.Select(result => result.Output) ?? Array.Empty<string>()));
                Console.WriteLine("PASS actual next native phase adds a separate observation and still moves to the first declared goal output.");
            }
            finally
            {
                Set(host, "TaskMarkers", markers);
                Main.tile = tiles;
                body.Bottom = previousFeet;
                body.velocity = previousVelocity;
                Call(Get(actor, "Behavior"), "PositionChanged", body);
            }
        }

        private static void ObserveLocalRecovery(Player body, Guid taskId, Func<CompanionTaskSnapshot> card, Action tick)
        {
            const int wall = 66, floor = 55;
            // This temporary obstruction is wholly inside the cloned corridor.
            // The regular task and Player.Update have to observe the collision,
            // request a new direction, then resume the very same marker task.
            for (int row = 46; row < floor; ++row) NativeToolsChecks.Tile(wall, row, TileID.Stone);
            try
            {
                int contact = -1, away = -1, retry = -1;
                float contactX = 0, retreat = 0;
                CompanionTaskSnapshot recovery = null;
                for (int frame = 0; frame < 300; ++frame)
                {
                    tick();
                    recovery = card();
                    Require(recovery?.TaskId == taskId && body.Right.X <= wall * 16 + .1f && !body.dead,
                        "the obstruction leaves the actor and original MoveTo intact");
                    if (contact < 0 && body.Right.X >= wall * 16 - 1)
                    {
                        contact = frame;
                        contactX = body.Right.X;
                    }
                    if (contact >= 0 && body.controlLeft && body.velocity.X < 0 && away < 0) away = frame;
                    // A new reply can stop the first retreat after just 0.08 px.
                    // Keep the greatest actual clearance even if the actor has
                    // already approached the wall again by the time we observe it.
                    if (away >= 0) retreat = Math.Max(retreat, contactX - body.Right.X);
                    if (recovery.State == "blocked" && recovery.Attempts.LastOrDefault()?.Reason == "route_recovery")
                    {
                        retry = frame;
                        break;
                    }
                    if (recovery.State == "failed") break;
                }
                Console.WriteLine($"GOAL RETRY contact={contact} away={away} retry={retry} feet={body.Bottom} retreat={retreat} " +
                    $"state={recovery?.State} last={recovery?.Attempts.LastOrDefault()?.Reason} detail={recovery?.Detail}");
                Require(contact >= 0 && away > contact && retry > away && retreat >= 8f &&
                    recovery?.TaskId == taskId && recovery.State == "blocked" &&
                    recovery.Attempts.LastOrDefault()?.Reason == "route_recovery",
                    "the real task observes a local route retry under the same native identity: " + recovery?.Detail);
            }
            finally
            {
                for (int row = 46; row < floor; ++row) Main.tile[wall, row] = new Tile();
            }
        }

        private static LlmTurn Reply(LlmRequest request, LlmToolCall[] calls, Action<LlmToolResult[]> receive)
        {
            var last = request.Messages.Last();
            if (last.Kind != LlmMessageKind.ToolResults) return Calls(calls);
            receive(last.Results.ToArray());
            return new LlmTurn("已读取队友情况。", Array.Empty<LlmToolCall>(), "{}");
        }

        private static void CheckBodyContinuation(object host, CompanionProfile profile, Player body,
            NativeCompanionChatChecks.Transport transport, Action tick, Action<Func<bool>> poll, Func<bool> idle,
            Func<CompanionTaskSnapshot> card, Action<string> send)
        {
            var inventory = body.inventory.ToArray();
            var feet = body.Bottom;
            var velocity = body.velocity;
            int life = body.statLife, selected = body.selectedItem;
            var actor = Call(host, "Owned", body);
            try
            {
                for (int i = 0; i < body.inventory.Length; i++) body.inventory[i] = new Item();
                body.inventory[0] = new Item(ItemID.Wood) { stack = 2 };
                body.inventory[1] = new Item(ItemID.Gel) { stack = 2 };
                var craft = Args(("operation", "craft_item"), ("arguments", Args(("item_type", (int)ItemID.Torch), ("amount", 3))));
                var wait = Args(("operation", "stand_by"), ("condition", Args(("observation", "has_item"),
                    ("arguments", Args(("item_type", (int)ItemID.DirtBlock))), ("expected", true), ("wait", true), ("timeout_ticks", 1800))));
                var stage = new object[] { craft, wait };
                int newBodyRequests = 0;
                LlmToolResult[] resumed = null;
                transport.Reply = request =>
                {
                    if (request.Messages.Last().Kind == LlmMessageKind.ToolResults)
                        return Task.FromResult(Reply(request, null, results => { if (request.PlayerText == null) resumed = results; }));
                    if (request.PlayerText != null) return Task.FromResult(Calls(
                        Tool("craft-then-wait", "interpret_goal", ("intent", "plan"), ("subject", "制作后等材料"),
                            ("requirements", new object[] { Args(("id", "制作后待命"), ("steps", stage)) })),
                        Submit("initial-body", stage)));
                    System.Threading.Interlocked.Increment(ref newBodyRequests);
                    return Task.FromResult(Calls(Submit("try-whole-stage-again", stage), Submit("only-remaining-condition", new object[] { wait })));
                };
                send("制作三支火把，等你的背包有泥土块后原地待命。");
                poll(idle);
                var admitted = card();
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return card()?.TaskId == admitted.TaskId && card().State == "waiting" && card().Attempts.Any(row =>
                        row.Operation == "craft_item" && row.State == "succeeded" && row.Completed == 3);
                });
                var craftReceipt = card().Attempts.Single(row => row.Operation == "craft_item");
                Require(Torches() == 3 && Pause(true), "the native stage crafted once and can be paused while its actual condition is false");

                var generation = (long)Get(actor, "Generation");
                body.KillMe(PlayerDeathReason.ByCustomReason("isolated companion goal continuation"), 999, 0);
                Require(body.dead && (long)Get(actor, "Generation") != generation && card()?.TaskId == admitted.TaskId &&
                    card().State == "paused", "a real original-game death renews body authority while preserving the paused goal and completed craft");
                body.respawnTimer = 1;
                NativeQuickItemChecks.Until(() => { tick(); return !body.dead; });
                for (int i = 0; i < 4; i++) tick();
                Require(Pause(false) && System.Threading.Volatile.Read(ref newBodyRequests) == 0 && Torches() == 3,
                    "revival alone retains the pause and pays no additional recipe costs");
                int empty = Array.FindIndex(body.inventory, 0, 50, item => item.IsAir);
                Require(empty >= 0, "the revived body has an empty main-inventory slot for the new condition evidence");
                body.inventory[empty] = new Item(ItemID.DirtBlock);
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return idle() && card()?.GoalId == admitted.GoalId && card().TaskId != admitted.TaskId && card().State == "succeeded";
                });
                var old = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, (Guid?)admitted.TaskId);
                var actual = card();
                string attempts = String.Join(" | ", old.Attempts.Concat(actual.Attempts).Select(row =>
                    row.Operation + "/" + row.State + "/" + row.Completed + "/" + row.AttemptId));
                Require(Torches() == 3 && old.Attempts.Single(row => row.Operation == "craft_item").AttemptId == craftReceipt.AttemptId &&
                    actual.Attempts.Single().Operation == "stand_by",
                    "the rebuilt body executes only standby, preserves the old craft receipt and never crafts again: torches " +
                    Torches() + " prior craft " + craftReceipt.AttemptId + " / " + attempts);
                Require(resumed?.Length == 2 && resumed[0].IsError && !resumed[1].IsError && resumed[0].Output.Contains("保留") &&
                    System.Threading.Volatile.Read(ref newBodyRequests) == 1,
                    "one body planning event rejects full replay and accepts only the original remaining condition: " + newBodyRequests + " / " +
                    String.Join(" | ", resumed?.Select(result => result.IsError + " " + result.Output) ?? Array.Empty<string>()));
                Console.WriteLine("PASS native companion goal revival preserves pause, attempt identity, and exact real craft.");

                int Torches() => body.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack);
                bool Pause(bool pause) => (bool)Call(host, "SetChatTaskPaused", profile.OwnerId, profile.Id, admitted.TaskId, pause);
                LlmToolCall Submit(string id, object[] steps) => Tool(id, "start_local_task", ("steps", steps));
            }
            finally
            {
                Array.Copy(inventory, body.inventory, inventory.Length);
                body.statLife = life;
                body.Bottom = feet;
                body.velocity = velocity;
                body.selectedItemState.Select(selected);
                body.selectedItemState.Update();
                Call(Get(actor, "Behavior"), "PositionChanged", body);
            }
        }

        private static void CheckMaterialWake(Player body, NativeCompanionChatChecks.Transport transport, Action tick,
            Action<Func<bool>> poll, Func<bool> idle, Func<CompanionTaskSnapshot> card, Action<string> send)
        {
            var inventory = body.inventory.ToArray();
            int selected = body.selectedItem;
            try
            {
                for (int i = 0; i < body.inventory.Length; i++) body.inventory[i] = new Item();
                body.inventory[0] = new Item(ItemID.DirtBlock);
                body.selectedItemState.Select(0);
                body.selectedItemState.Update();

                var craft = Tool("craft-torch", "start_local_task", ("operation", "craft_item"),
                    ("arguments", Args(("item_type", (int)ItemID.Torch), ("amount", 3))));
                int diagnostics = 0;
                transport.Reply = request =>
                {
                    if (request.Messages.Last().Kind == LlmMessageKind.ToolResults)
                        return Task.FromResult(Reply(request, null, _ => { }));
                    if (request.PlayerText != null) return Task.FromResult(Calls(craft));
                    if (System.Threading.Interlocked.Increment(ref diagnostics) == 1)
                        return Task.FromResult(new LlmTurn("需要先补齐制作材料。", Array.Empty<LlmToolCall>(), "{}"));
                    return Task.FromResult(Calls(craft));
                };
                send("制作三支火把。");
                poll(idle);
                var accepted = card();
                NativeQuickItemChecks.Until(() => { tick(); return idle() && System.Threading.Volatile.Read(ref diagnostics) == 1; });
                Require(card()?.State == "failed" && card()?.TaskId == accepted.TaskId && body.inventory.All(item => item.type != ItemID.Torch),
                    "a genuine missing-material outcome asks once and cannot manufacture a torch");
                for (int i = 0; i < 302; i++) tick();
                Require(System.Threading.Volatile.Read(ref diagnostics) == 1, "an unchanged native shortage does not issue another model request");

                body.inventory[10] = new Item(ItemID.Wood);
                body.inventory[11] = new Item(ItemID.Gel);
                NativeQuickItemChecks.Until(() =>
                {
                    tick();
                    return idle() && card()?.GoalId == accepted.GoalId && card()?.TaskId != accepted.TaskId && card()?.State == "succeeded";
                });
                Require(System.Threading.Volatile.Read(ref diagnostics) == 2 &&
                    body.inventory.Where(item => item.type == ItemID.Torch).Sum(item => item.stack) == 3,
                    "actual recipe material makes the same goal actionable once and yields native inventory output");
                Console.WriteLine("PASS public companion goals: three protocols, scoped tasks, native continuation, current facts and materials replan.");
            }
            finally
            {
                Array.Copy(inventory, body.inventory, inventory.Length);
                body.selectedItemState.Select(selected);
                body.selectedItemState.Update();
            }
        }

        private static void CheckPublicProtocolShape(LlmRequest request)
        {
            var assembly = typeof(LlmHttpTransport).Assembly;
            var protocolFactory = assembly.GetType("JueMingR.Infrastructure.Llm.LlmProtocol", true).GetMethod("For");
            var json = assembly.GetType("JueMingR.Infrastructure.Llm.LlmJson", true);
            var callArgs = Args(("operation", "move_to"), ("arguments", Args(("destination", "left_ocean"))));
            var write = json.GetMethod("Write");
            string serialized = (string)write.Invoke(null, new object[] { callArgs });
            var function = Args(("name", "start_local_task"), ("arguments", serialized));
            foreach (string presetId in new[] { "deepseek_official_chat", "openai_official_responses", "claude_official_messages" })
            {
                var preset = LlmPresetCatalog.Load().Single(entry => entry.Id == presetId);
                var options = new LlmConnectionSettings { Model = "public-contract-fixture", Protocol = preset.Protocol };
                var connection = new LlmConnectionSnapshot(Guid.NewGuid(), presetId, options, preset, null, new Uri(preset.BaseUrl), null);
                var protocol = protocolFactory.Invoke(null, new object[] { preset.Protocol, false });
                var encoded = (Dictionary<string, object>)protocol.GetType().GetMethod("Encode").Invoke(protocol,
                    new object[] { connection, options, request });
                var tools = ((IEnumerable<object>)encoded["tools"]).Cast<Dictionary<string, object>>().Select(entry =>
                    preset.Protocol == "openai_chat" ? (Dictionary<string, object>)entry["function"] : entry);
                var start = tools.Single(entry => Equals(entry["name"], "start_local_task"));
                string schema = (string)write.Invoke(null,
                    new[] { start[preset.Protocol == "anthropic_messages" ? "input_schema" : "parameters"] });
                Require(schema.Contains("\"operation\"") && schema.Contains("\"arguments\"") && schema.Contains("\"steps\""),
                    "actual " + preset.Protocol + " wire advertises the same public task contract");

                object sample;
                if (preset.Protocol == "openai_chat")
                {
                    var tool = Args(("id", "move"), ("type", "function"), ("function", function));
                    var message = Args(("role", "assistant"), ("tool_calls", new object[] { tool }));
                    sample = Args(("choices", new object[] { Args(("finish_reason", "tool_calls"), ("message", message)) }));
                }
                else if (preset.Protocol == "openai_responses")
                    sample = Args(("status", "completed"), ("output", new object[] { Args(("type", "function_call"),
                        ("id", "item-move"), ("call_id", "move"), ("name", "start_local_task"), ("arguments", serialized), ("status", "completed")) }));
                else
                    sample = Args(("stop_reason", "tool_use"), ("content", new object[] {
                        Args(("type", "tool_use"), ("id", "move"), ("name", "start_local_task"), ("input", callArgs)) }));
                var turn = (LlmTurn)protocol.GetType().GetMethod("Decode").Invoke(protocol, new[] { sample });
                var decoded = turn.ToolCalls.Single();
                Require(decoded.Name == "start_local_task" && Equals(decoded.Arguments["operation"], "move_to") &&
                    Equals(((IReadOnlyDictionary<string, object>)decoded.Arguments["arguments"])["destination"], "left_ocean"),
                    "actual " + preset.Protocol + " decode keeps the direct action and typed destination without a wrapper");
            }
        }

        private static LlmTurn Calls(params LlmToolCall[] calls) => new LlmTurn("", calls, "{}");
        private static LlmToolCall Tool(string id, string name, params (string Key, object Value)[] fields) =>
            new LlmToolCall(id, name, "{}", Args(fields));
        private static Dictionary<string, object> Args(params (string Key, object Value)[] fields) =>
            fields.ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);
    }
}
