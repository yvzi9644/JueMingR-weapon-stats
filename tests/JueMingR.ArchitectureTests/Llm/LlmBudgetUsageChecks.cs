using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Llm;

namespace JueMingR.ArchitectureTests
{
    internal static partial class LlmConnectionChecks
    {
        private static async Task UsageProtocolWire()
        {
            foreach (var preset in new[] { "openai_official_chat", "openai_official_responses", "claude_official_messages", "deepseek_official_chat" })
            {
                foreach (bool streaming in new[] { false, true })
                {
                    var connection = Connection(preset, streaming);
                    long expectedLength = 0;
                    using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                    {
                        string body = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        Require(body.Length == expectedLength && body.Contains("一二"), "measured size matches actual UTF-16 wire");
                        Require(body.Contains("include_usage") == (preset == "openai_official_chat" && streaming),
                            "optional usage stream setting stays on the supported official consumer");
                        string payload = UsageResponse(preset, streaming);
                        return streaming ? Events(payload, fragmented: true) : Json(payload);
                    })))
                    {
                        var request = new LlmRequest("test", new[] { LlmMessage.User("一二") }, Array.Empty<LlmToolDefinition>());
                        expectedLength = transport.MeasureRequest(connection, request);
                        Require(!request.WasSent && request.ReportedUsage == null, "meter alone never sends");
                        var answer = await transport.CompleteAsync(connection, request, null, CancellationToken.None).ConfigureAwait(false);
                        Require(request.WasSent && answer.Usage.Input == 300 && answer.Usage.Output == 40 && answer.Usage.Total == 340 &&
                            answer.Usage.CacheRead == 70, "one complete report normalizes cache and duplicate cumulative events: " + preset);
                        Require(preset != "claude_official_messages" || answer.Usage.CacheWrite == 30, "Anthropic cache write counted once");
                    }
                }
            }
            var interrupted = Connection("claude_official_messages", true);
            var partial = new LlmRequest("test", new[] { LlmMessage.User("stop") }, Array.Empty<LlmToolDefinition>());
            using (var transport = new LlmHttpTransport(_ => new Fixture(http => Events(
                E("{\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":220,\"output_tokens\":1}}}")))))
            {
                await Failure(() => transport.CompleteAsync(interrupted, partial, null, CancellationToken.None), LlmFailure.Incomplete).ConfigureAwait(false);
                Require(partial.WasSent && partial.ReportedUsage.Input == 220 && partial.ReportedUsage.Output == null,
                    "interruption preserves reported inputs and does not count provisional output");
            }
        }

        private static string UsageResponse(string preset, bool streaming)
        {
            if (preset == "claude_official_messages")
            {
                const string input = "{\"input_tokens\":200,\"cache_read_input_tokens\":70,\"cache_creation_input_tokens\":30";
                const string blocks = "[{\"type\":\"text\",\"text\":\"done\"}]";
                if (!streaming) return "{\"content\":" + blocks + ",\"stop_reason\":\"end_turn\",\"usage\":" + input + ",\"output_tokens\":40}}";
                const string delta = "{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"output_tokens\":40}}";
                return E("{\"type\":\"message_start\",\"message\":{\"content\":" + blocks + ",\"usage\":" + input + ",\"output_tokens\":1}}}") +
                    E(delta) + E(delta) + E("{\"type\":\"message_stop\"}");
            }
            if (preset == "openai_official_responses")
            {
                const string response = "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"done\"}]}]," +
                    "\"usage\":{\"input_tokens\":300,\"output_tokens\":40,\"total_tokens\":340,\"input_tokens_details\":{\"cached_tokens\":70}}}";
                return streaming ? E("{\"type\":\"response.completed\",\"response\":" + response + "}") : response;
            }
            const string usage = "\"usage\":{\"prompt_tokens\":300,\"completion_tokens\":40,\"total_tokens\":340,\"prompt_cache_hit_tokens\":70,\"prompt_cache_miss_tokens\":230}";
            if (!streaming) return "{\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"done\"},\"finish_reason\":\"stop\"}]," + usage + "}";
            const string choice = "\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"done\"},\"finish_reason\":\"stop\"}]";
            string total = E("{\"choices\":[]," + usage + "}");
            return preset == "deepseek_official_chat" ? E("{" + choice + "," + usage + "}") + E("[DONE]") :
                E("{" + choice + "}") + total + total + E("[DONE]");
        }

        private static async Task SameTurnRecovery()
        {
            var connection = Connection("deepseek_official_chat", false);
            const string user = "去我刚才那里挖三块铜矿，挖完在那里等我";
            const string fact = "任务 f1 已受理；实际只挖了一块，另有一块待确认";
            int requests = 0, actions = 0;
            LlmChatProgress last = null;
            var total = new LlmUsageTotals();
            using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
            {
                string body = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                ++requests;
                Require(body.Length <= connection.InputBudget, "no attempted provider request over the actual budget");
                if (requests == 1) return Json("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"reasoning_content\":\"" +
                    new string('p', connection.InputBudget) + "\",\"tool_calls\":[{\"id\":\"one\",\"type\":\"function\",\"function\":{\"name\":\"action\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"tool_calls\"}]," +
                    "\"usage\":{\"prompt_tokens\":300,\"completion_tokens\":40}}");
                Require(body.Contains(user) && body.Contains(fact) && !body.Contains("\"tool_call_id\"") &&
                    !body.Contains("reasoning_content"), "fresh legal segment keeps original words and real public fact together");
                return Json("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"已知只完成一块。\"},\"finish_reason\":\"stop\"}]," +
                    "\"usage\":{\"prompt_tokens\":190,\"completion_tokens\":25}}");
            })))
            {
                var wire = new List<LlmMessage> { LlmMessage.User(user) };
                var answer = await CompanionChat.RunAsync(transport, connection, "发送脚点 20,40", wire,
                    new[] { new LlmToolDefinition("action", "One fixture action", "{\"type\":\"object\"}") },
                    (call, token) => { actions++; return Task.FromResult(new LlmToolResult(call.Id, fact, recoveryFact: fact)); }, null,
                    CancellationToken.None, originalText: user, progress: update => last = update,
                    usage: sample => total = total.Add(sample)).ConfigureAwait(false);
                Require(answer.Text.Contains("完成一块") && requests == 2 && actions == 1 && last.Compactions > 0 &&
                    last.ModelTurns == 2 && last.ToolCalls == 1 && total.Input == 490 && total.Output == 65 && total.Total == 555,
                    "one player message continues after genuine pressure and reports actual use across both requests");
                total = total.Add(null);
                Require(total.Requests == 3 && total.UnknownRequests == 1 && total.Total == 555,
                    "missing usage stays separate from 555 known tokens");
            }
        }

        private static async Task AutomaticModelWindow()
        {
            string root = Path.Combine(Path.GetTempPath(), "jmr-window-fixture-" + Guid.NewGuid().ToString("N"));
            Guid player = Guid.NewGuid(), profile = Guid.NewGuid(), standard, limited, discovered;
            string path = Path.Combine(root, "JueMingRData", "Llm", "connections.json");
            int posts = 0, listings = 0;
            using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
            {
                if (http.Method == HttpMethod.Get)
                {
                    listings++;
                    return Json("{\"data\":[{\"id\":\"other-flash\",\"context_window\":65536,\"max_output_tokens\":12000}," +
                        "{\"id\":\"missing-metadata\"}]}");
                }
                posts++;
                return Json(UsageResponse("deepseek_official_chat", false));
            })))
            try
            {
                using (var store = new LlmFileStore(root))
                {
                    var connections = new LlmConnections(Presets, store, transport);
                    await connections.InitializeAsync().ConfigureAwait(false);
                    var draft = NewDraft(connections, "deepseek_official_chat", false);
                    standard = draft.Id;
                    draft.Model = "deepseek-flash";
                    draft.InputBudget = 12000;
                    draft.MaxModelTurns = 4;
                    draft.MaxToolCalls = 8;
                    await connections.SaveAndUseAsync(draft).ConfigureAwait(false);
                    draft = NewDraft(connections, "deepseek_official_chat", false);
                    limited = draft.Id;
                    draft.InputBudget = 18000;
                    draft.MaxModelTurns = 4;
                    draft.MaxToolCalls = 8;
                    await connections.SaveAsync(draft).ConfigureAwait(false);
                }
                string oldBytes = File.ReadAllText(path).Replace("\"version\":2", "\"version\":1").Replace(",\"modelInfo\":null", "");
                File.WriteAllText(path, oldBytes);
                using (var store = new LlmFileStore(root))
                {
                    var connections = new LlmConnections(Presets, store, transport);
                    await connections.InitializeAsync().ConfigureAwait(false);
                    Require(File.ReadAllText(path) == oldBytes && listings == 0, "legacy load neither writes nor fetches");
                    Require(connections.TryResolve(player, profile, out var installed, out _) && installed.Id == standard &&
                        installed.ContextWindowTokens == 1048576 && installed.MaximumOutputTokens == 393216 &&
                        !installed.HasManualInputBudget && installed.MaxModelTurns > 4 && installed.MaxToolCalls > 8,
                        "already configured official model gets its published window and automatic budget");
                    var manual = connections.Edit(limited);
                    Require(manual.InputBudget == 18000 && manual.MaxModelTurns == 4 && manual.MaxToolCalls == 8,
                        "an old connection with a differing limit keeps its whole explicit tuple");
                    var draft = NewDraft(connections, "deepseek_official_chat", false);
                    discovered = draft.Id;
                    var models = await connections.DiscoverAsync(draft, CancellationToken.None).ConfigureAwait(false);
                    Require(models.Single(model => model.Id == "missing-metadata").ContextWindowTokens == null,
                        "an omitted provider field remains unknown");
                    draft.Model = "other-flash";
                    await connections.SaveAndUseAsync(draft).ConfigureAwait(false);
                }
                using (var store = new LlmFileStore(root))
                {
                    var connections = new LlmConnections(Presets, store, transport);
                    await connections.InitializeAsync().ConfigureAwait(false);
                    Require(connections.TryResolve(player, profile, out var captured, out _) && captured.Id == discovered &&
                        captured.ContextWindowTokens == 65536 && captured.ReservedOutputTokens == 12000,
                        "provider discovery survives model selection and reopen with its output reserve");
                    var request = new LlmRequest("test", new[] { LlmMessage.User(new string('a', 25000)) }, Array.Empty<LlmToolDefinition>());
                    Require(transport.MeasureRequest(captured, request) > 12000 && !request.ExceedsModelWindow,
                        "normal request can exceed the historic economy budget");
                    await transport.CompleteAsync(captured, request, null, CancellationToken.None).ConfigureAwait(false);
                    var oversized = new LlmRequest("test", new[] { LlmMessage.User(new string('a', 55000)) }, Array.Empty<LlmToolDefinition>());
                    Require(transport.MeasureRequest(captured, oversized) < captured.InputBudget && oversized.ExceedsModelWindow,
                        "output headroom is separate from UTF-16 length");
                    await Failure(() => transport.CompleteAsync(captured, oversized, null, CancellationToken.None), LlmFailure.Configuration)
                        .ConfigureAwait(false);
                    Require(posts == 1 && listings == 1 && !oversized.WasSent, "local guard rejects without another paid request");
                    await connections.SetDefaultAsync(limited).ConfigureAwait(false);
                    Require(connections.TryResolve(player, profile, out var unknown, out _) && unknown.ContextWindowTokens == null,
                        "another model does not borrow the discovered window");
                }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private static async Task ProgressAwareTurns()
        {
            foreach (bool advances in new[] { true, false })
            {
                var connection = Connection("deepseek_official_chat", false, modelTurns: 0, toolCalls: -1);
                var tools = new[] { new LlmToolDefinition("observe", "Inspect the next fact", "{\"type\":\"object\"}") };
                int sent = 0, calls = 0;
                int expected = advances ? 10 : 3;
                LlmChatProgress last = null;
                using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                {
                    sent++;
                    string body = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    bool forcedTextOnly = body.Contains("\"tool_choice\":\"none\"");
                    Require(forcedTextOnly == (!advances && sent == expected + 1), "only the stalled run is forced to close");
                    if (sent <= expected) return Json(StructuredChatCall("call_" + sent, "observe"));
                    return advances ? Json(UsageResponse("deepseek_official_chat", false)) :
                        Json(ChatTextReply("<｜DSML｜invoke name=\"observe\"></｜DSML｜invoke>"));
                })))
                {
                    var answer = await CompanionChat.RunAsync(transport, connection, "test",
                        new List<LlmMessage> { LlmMessage.User("调查") }, tools,
                        (call, token) =>
                        {
                            calls++;
                            return Task.FromResult(new LlmToolResult(call.Id, advances ? "new fact " + calls : "same fact"));
                        }, null, CancellationToken.None, progress: update => last = update,
                        recoverFormatProgress: () => "已看过同一片区域，没有找到新地点。").ConfigureAwait(false);
                    Require(calls == expected && sent == expected + 1 && last.ModelTurns == sent && last.ToolCalls == expected,
                        "progress carries or closes the regular request loop");
                    if (advances)
                        Require(answer.Text == "done" && last.LastInputTokens == 300, "reported input belongs to the latest received request");
                    else
                        Require(answer.Text == "已看过同一片区域，没有找到新地点。" && last.SuppressedToolMarkup && last.LastInputTokens == null,
                            "a malformed forced final response carries verified progress and does not reuse prior usage");
                }
            }
        }

        private static async Task ToolMarkupInText()
        {
            const string player = "你去最近的沙漠水池钓鱼";
            const string middle = "<｜DSML｜calls><||DSML||invoke name=\"observe\"><｜DSML｜parameter name=\"query\">水池</｜DSML｜parameter>" +
                "</||DSML||invoke></｜DSML｜calls>";
            const string status = "找到了沙漠晶塔，尚未确认钓鱼地点。";
            foreach (bool streaming in new[] { true, false })
            foreach (bool structured in new[] { true, false })
            {
                int sent = 0, executed = 0;
                var delivered = new List<string>();
                var wire = new List<LlmMessage> { LlmMessage.User(player) };
                var tools = new[] { new LlmToolDefinition("observe", "Inspect the actual world", "{\"type\":\"object\"}") };
                using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                {
                    sent++;
                    if (sent == 2)
                    {
                        string body = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        Require(body.Contains("verified-world-fact") && !body.Contains("DSML"),
                            "only structured call and verified result enter the next provider request");
                    }
                    string text = sent == 2 ? "查完了。" : "我先看看。 " + middle + " 还在找。";
                    bool withCall = sent == 1 && structured;
                    if (!streaming) return Json(withCall ? StructuredChatCall("real", "observe", text) : ChatTextReply(text));
                    return Events(ChatTextEvents(text, withCall) + E("[DONE]"), fragmented: true);
                })))
                {
                    var final = await CompanionChat.RunAsync(transport, Connection("deepseek_official_chat", streaming), "test", wire,
                        structured ? tools : Array.Empty<LlmToolDefinition>(), (call, token) =>
                        {
                            executed++;
                            Require(call.Id == "real", "one structured event grants the only call");
                            return Task.FromResult(new LlmToolResult(call.Id, "verified-world-fact"));
                        }, delivered.Add, CancellationToken.None, recoverFormatProgress: () => status).ConfigureAwait(false);
                    Require(!string.Concat(delivered).Contains("DSML") && !final.Text.Contains("DSML") &&
                        wire.All(message => message.Turn?.WireJson?.Contains("DSML") != true), "public stream, final text and retained replay are clean");
                    if (structured)
                        Require(executed == 1 && sent == 2 && final.Text == "查完了。", "structured tool round still closes once");
                    else
                        Require(executed == 0 && sent == 1 && final.Text.Contains("还在找") && final.Text.Contains(status) && final.WireJson == null,
                            "text-only markup preserves normal prose and returns actual local progress");
                }
            }
            var request = new LlmRequest("test", new[] { LlmMessage.User(player) }, Array.Empty<LlmToolDefinition>());
            var visible = new List<string>();
            using (var transport = new LlmHttpTransport(connection => new Fixture(_ => Events(
                E("{\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":" + JsonString("保留这段。<｜DSML｜calls><｜DS") + "}}]}"),
                fragmented: true))))
                await Failure(() => transport.CompleteAsync(Connection("deepseek_official_chat", true), request, visible.Add, CancellationToken.None),
                    LlmFailure.Incomplete).ConfigureAwait(false);
            Require(string.Concat(visible) == "保留这段。" && request.SuppressedToolMarkup, "interruption keeps only verified public prose");
            using (var transport = new LlmHttpTransport(connection => new Fixture(_ => Json(ChatTextReply("示例 " + middle)))))
            {
                var explanatory = new LlmRequest("test", new[] { LlmMessage.User("请解释 DSML 语法并给出示例") }, Array.Empty<LlmToolDefinition>());
                var result = await transport.CompleteAsync(Connection("deepseek_official_chat", false), explanatory, null, CancellationToken.None)
                    .ConfigureAwait(false);
                Require(result.Text.Contains(middle) && !result.SuppressedToolMarkup && result.ToolCalls.Count == 0,
                    "literal syntax remains visible when the player requests a DSML explanation");
            }
            await ActionFormatCorrection(player, middle).ConfigureAwait(false);
            string root = Path.Combine(Path.GetTempPath(), "jmr-dsml-fixture-" + Guid.NewGuid().ToString("N"));
            try
            {
                Guid owner = Guid.NewGuid(), profile = Guid.NewGuid();
                using (var store = new LlmFileStore(root))
                {
                    var now = DateTimeOffset.UtcNow;
                    await store.LoadHistoryAsync(owner, profile).ConfigureAwait(false);
                    await store.SaveHistoryAsync(owner, profile, new[] {
                        new LlmHistoryEntry(Guid.NewGuid(), "user", player, now),
                        new LlmHistoryEntry(Guid.NewGuid(), "assistant", middle, now),
                        new LlmHistoryEntry(Guid.NewGuid(), "assistant", "保留正文 " + middle, now),
                        new LlmHistoryEntry(Guid.NewGuid(), "user", "解释 DSML 语法", now),
                        new LlmHistoryEntry(Guid.NewGuid(), "assistant", "示例 " + middle, now)
                    }).ConfigureAwait(false);
                    var loaded = await store.LoadHistoryAsync(owner, profile).ConfigureAwait(false);
                    Require(loaded.Count == 4 && loaded[1].Text.Trim() == "保留正文" && loaded[3].Text.Contains(middle),
                        "archive recovery excludes mechanism markup and keeps the real explanation");
                }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private static async Task ToolCompletionMetadata()
        {
            const string markup = "可见文字<｜DSML｜invoke name=\"sample\"></｜DSML｜invoke>";
            foreach (bool streaming in new[] { false, true })
            foreach (string ending in new[] { "stop", "length", "aborted", "content_filter" })
            {
                var tools = new[] { new LlmToolDefinition("sample", "Inspect", "{\"type\":\"object\"}") };
                using (var transport = new LlmHttpTransport(_ => new Fixture(http => streaming
                    ? Events(ChatTextEvents(markup, false).Replace("\"stop\"", "\"" + ending + "\"") + E("[DONE]"), fragmented: true)
                    : Json(ChatTextReply(markup).Replace("\"stop\"", "\"" + ending + "\"")))))
                {
                    var request = new LlmRequest("test", new[] { LlmMessage.User("查看") }, tools, textOnly: true);
                    var connection = Connection("deepseek_official_chat", streaming);
                    if (ending == "stop")
                    {
                        var turn = await transport.CompleteAsync(connection, request, null, CancellationToken.None).ConfigureAwait(false);
                        Require(turn.ToolCalls.Count == 0 && turn.Text == "可见文字", "filtered text has no structured effect");
                    }
                    else await Failure(() => transport.CompleteAsync(connection, request, null, CancellationToken.None),
                        LlmFailure.Incomplete).ConfigureAwait(false);
                    LlmCompletionState expected = ending == "stop" ? LlmCompletionState.Complete :
                        ending == "length" ? LlmCompletionState.Truncated :
                        ending == "content_filter" ? LlmCompletionState.Refused : LlmCompletionState.Interrupted;
                    Require(request.Completion?.Code == ending && request.Completion.State == expected && request.Completion.EndSignal &&
                        request.Completion.StructuredCalls == 0 && request.SuppressedToolMarkup && request.WireToolsDisabled &&
                        request.AdvertisedToolCount == 1, "the actual wire stop, suppression and local permission are independent: " + ending);
                }
            }
        }

        private static async Task KnownProviderStops()
        {
            const string function = "{\"type\":\"function_call\",\"id\":\"fc_x\",\"call_id\":\"call_x\",\"name\":\"sample\",\"arguments\":\"{}\",\"status\":\"completed\"}";
            (string Preset, string Stop, LlmCompletionState State, bool Stream, string Body)[] cases =
            {
                (Preset: "openai_official_chat", Stop: "content_filter", State: LlmCompletionState.Refused, Stream: false,
                    Body: StructuredChatCall("call_x", "sample").Replace("\"finish_reason\":\"tool_calls\"", "\"finish_reason\":\"content_filter\"")),
                ("openai_official_responses", "content_filter", LlmCompletionState.Refused, false,
                    "{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"content_filter\"},\"output\":[" + function + "]}"),
                ("openai_official_responses", "context_length_exceeded", LlmCompletionState.ContextWindow, false,
                    "{\"status\":\"failed\",\"error\":{\"code\":\"context_length_exceeded\"},\"output\":[" + function + "]}"),
                ("claude_official_messages", "refusal", LlmCompletionState.Refused, false,
                    "{\"stop_reason\":\"refusal\",\"content\":[{\"type\":\"tool_use\",\"id\":\"call_x\",\"name\":\"sample\",\"input\":{}}]}"),
                ("claude_official_messages", "model_context_window_exceeded", LlmCompletionState.ContextWindow, true,
                    E("{\"type\":\"message_start\",\"message\":{\"content\":[]}}") +
                    E("{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"tool_use\",\"id\":\"call_x\",\"name\":\"sample\",\"input\":{}}}") +
                    E("{\"type\":\"content_block_stop\",\"index\":0}") +
                    E("{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"model_context_window_exceeded\"}}") +
                    E("{\"type\":\"message_stop\"}"))
            };
            var tools = new[] { new LlmToolDefinition("sample", "Inspect", "{\"type\":\"object\"}") };
            foreach (var item in cases)
            {
                int sent = 0, dispatched = 0;
                LlmChatProgress progress = null;
                using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                {
                    sent++;
                    return item.Stream ? Events(item.Body, fragmented: true) : Json(item.Body);
                })))
                {
                    var connection = Connection(item.Preset, item.Stream, modelTurns: 5);
                    var result = await CompanionChat.RunAsync(transport, connection, "Inspect",
                        new List<LlmMessage> { LlmMessage.User("确认结果") }, tools,
                        (call, _) => { dispatched++; return Task.FromResult(new LlmToolResult(call.Id, "unexpected")); },
                        null, CancellationToken.None, originalText: "确认结果", recoverActionFormat: () => true,
                        progress: value => progress = value).ConfigureAwait(false);
                    var completion = progress.Exchanges.Single().Completion;
                    Require(sent == 1 && dispatched == 0 && completion.State == item.State && completion.Code == item.Stop &&
                        completion.EndSignal && completion.StructuredCalls == 1 &&
                        result.LocalNotice.Contains(item.State == LlmCompletionState.Refused ? "拒绝或过滤" : "上下文窗口"),
                        "known stop is distinct from a malformed but correctable tool group: " + item.Preset + "/" + item.Stop);
                }
            }
        }

        private static async Task SingleToolPlayerBudget()
        {
            var connection = Connection("openai_official_chat", false, modelTurns: 5, toolCalls: 1);
            var available = new[] {
                new LlmToolDefinition("find_game", "Read game facts", "{\"type\":\"object\"}"),
                new LlmToolDefinition("interpret_player_request", "Read the player's instruction", "{\"type\":\"object\"}"),
                new LlmToolDefinition("start_local_task", "Submit a new action", "{\"type\":\"object\"}")
            };
            foreach (bool wantsAction in new[] { false, true })
            {
                bool sealedAction = false;
                int requests = 0, dispatched = 0;
                using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                {
                    string json = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (++requests == 1)
                    {
                        Require(json.Contains(CompanionChat.OneToolGameLimit) && !json.Contains("\"name\":\"start_local_task\""),
                            "the first exchange can only query or interpret");
                        return Json(StructuredChatCall("read", wantsAction ? "interpret_player_request" : "find_game"));
                    }
                    Require(json.Contains("\"tool_choice\":\"none\"") && json.Contains("verified local read"),
                        "the one legitimate read reaches the provider's closing exchange");
                    return Json(ChatTextReply("已核对。"));
                })))
                {
                    var result = await CompanionChat.RunAsync(transport, connection, "Read or act",
                        new List<LlmMessage> { LlmMessage.User("当前玩家消息") }, available,
                        (call, _) =>
                        {
                            dispatched++;
                            sealedAction = call.Name == "interpret_player_request";
                            return Task.FromResult(new LlmToolResult(call.Id, "verified local read"));
                        }, null, CancellationToken.None,
                        selectTools: tools => sealedAction ? tools : tools.Take(2).ToArray(),
                        recoverPendingAction: () => sealedAction).ConfigureAwait(false);
                    Require(requests == 2 && dispatched == 1 && result.Text == "已核对。" &&
                        result.LocalNotice == (wantsAction ? CompanionChat.OneToolGameLimit : null),
                        "one tool admits a read only, with a specific notice for an unsubmitted new action");
                }
            }
            int testRequests = 0;
            using (var transport = new LlmHttpTransport(_ => new Fixture(http => ++testRequests == 1
                ? Json(StructuredChatCall("test", "check_connection"))
                : Json(ChatTextReply("测试完成。")))))
            {
                var test = await CompanionChat.TestToolsAsync(transport, connection, CancellationToken.None).ConfigureAwait(false);
                Require(test.Success && testRequests == 2 && test.Description.Contains(CompanionChat.OneToolGameLimit),
                    "a successful protocol test presents the separate game action budget");
            }
        }

        private static async Task DetailReacquisition()
        {
            var original = Connection("deepseek_official_chat", false, modelTurns: 8, toolCalls: 12);
            var settings = original.CopySettings();
            settings.InputBudget = 5300;
            var connection = new LlmConnectionSnapshot(original.Id, original.WireIdentity, settings, original.Preset,
                original.Secrets, original.Endpoint, original.DiscoveryEndpoint);
            const string privateParameter = "complete_executable_parameter_name";
            string firstDetail = new string('a', 3070) + privateParameter;
            string secondDetail = new string('b', 3100);
            var tools = new[] { new LlmToolDefinition("observe", "Read one capability", "{\"type\":\"object\"}") };
            int sent = 0;
            LlmChatProgress progress = null;
            using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
            {
                string input = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                sent++;
                if (sent == 3) Require(!input.Contains(privateParameter),
                    "first complete capability was actually evicted from the provider segment");
                if (sent == 4) Require(input.Contains(privateParameter) && !input.Contains("\"tool_choice\":\"none\""),
                    "complete re-acquired parameters still reach an actionable provider segment");
                return sent < 4 ? Json(StructuredChatCall("detail-" + sent, "observe")) : Json(ChatTextReply("已核对。"));
            })))
            {
                var outcome = await CompanionChat.RunAsync(transport, connection, "test", new List<LlmMessage> { LlmMessage.User("核对参数") },
                    tools, (call, _) => Task.FromResult(new LlmToolResult(call.Id, sent == 2 ? secondDetail : firstDetail,
                        recoveryFact: "已读取游戏能力。", repeated: sent == 3, factIdentity: sent == 2 ? "other capability" : "first capability")),
                    null, CancellationToken.None, originalText: "核对参数", progress: observed => progress = observed).ConfigureAwait(false);
                Require(outcome.Text == "已核对。" && progress.Compactions >= 1 && sent == 4,
                    "closed provider turn keeps the original user message and the re-acquired capability detail");
            }
        }

        private static async Task ActionFormatCorrection(string player, string markup)
        {
            const string corrected = "上次工具格式无效。这次请用接口的结构化工具字段。";
            const string receipt = "同一项钓鱼任务已接单。";
            var tools = new[] { new LlmToolDefinition("start_local_task", "Submit a checked task", "{\"type\":\"object\"}") };
            foreach (int limit in new[] { 2, 4 })
            {
                foreach (bool invalidStructured in new[] { false, true })
                {
                    int sent = 0, dispatched = 0, malformed = 0;
                    var wire = new List<LlmMessage> { LlmMessage.User(player) };
                    var connection = Connection("deepseek_official_chat", false, modelTurns: limit);
                    using (var transport = new LlmHttpTransport(_ => new Fixture(http =>
                    {
                        string body = http.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        Require(body.Length <= connection.InputBudget && body.Contains(player) && !body.Contains("DSML"),
                            "every actual request preserves raw player text, without replaying malformed markup or exceeding budget");
                        switch (++sent)
                        {
                            case 1:
                                Require(!body.Contains(corrected), "correction begins only after a format failure");
                                return Json(invalidStructured ? StructuredChatCall("bad", "start_local_task").Replace("\"arguments\":\"{}\"", "\"arguments\":\"[]\"") :
                                    ChatTextReply(markup));
                            case 2:
                                Require(body.Contains(corrected) && body.Contains("\"tools\"") && !body.Contains("\"tool_choice\":\"none\"") && !body.Contains("\"bad\""),
                                    "one corrective request can actually send a structured action and starts from valid history");
                                return Json(StructuredChatCall("actual", "start_local_task"));
                            default:
                                Require(!body.Contains(corrected) && body.Contains(receipt), "the accepted structured result is sent to the model once");
                                return Json(ChatTextReply(markup));
                        }
                    })))
                    {
                        var result = await CompanionChat.RunAsync(transport, connection, "test", wire, tools, (call, _) =>
                        {
                            Require(call.Id == "actual", "only a complete structured call is executed");
                            dispatched++;
                            return Task.FromResult(new LlmToolResult(call.Id, receipt));
                        }, null, CancellationToken.None, originalText: player,
                            recoverFormatProgress: () => dispatched != 0 ? receipt : "队友还没出发。",
                            recoverActionFormat: () => { malformed++; return dispatched == 0; }).ConfigureAwait(false);
                        Require(limit == 2 ? sent == 1 && dispatched == 0 && malformed == 1 && result.Text == "队友还没出发。" :
                            sent == 3 && dispatched == 1 && malformed == 2 && result.Text == receipt,
                            "correction never exceeds the tool-enabled exchange budget or repeats an accepted task");
                    }
                }
            }
        }

        private static string ChatTextEvents(string text, bool withCall)
        {
            string events = E("{\"choices\":[{\"delta\":{\"role\":\"assistant\"}}]}");
            // Split attributes and tag names across SSE deltas and split
            // the UTF-8 stream separately inside the fixture response.
            foreach (char unit in text)
                events += E("{\"choices\":[{\"delta\":{\"content\":" + JsonString(unit.ToString()) + "}}]}");
            return events + (withCall ?
                E("{\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"real\",\"type\":\"function\"," +
                    "\"function\":{\"name\":\"observe\",\"arguments\":\"{}\"}}]},\"finish_reason\":\"tool_calls\"}]}") :
                E("{\"choices\":[{\"finish_reason\":\"stop\"}]}"));
        }

        private static string JsonString(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        private static string ChatTextReply(string text) => "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" +
            JsonString(text) + "},\"finish_reason\":\"stop\"}]}";
        private static string StructuredChatCall(string id, string name, string text = "") =>
            "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + JsonString(text) +
            ",\"tool_calls\":[{\"id\":" + JsonString(id) + ",\"type\":\"function\",\"function\":{\"name\":" + JsonString(name) +
            ",\"arguments\":\"{}\"}}]},\"finish_reason\":\"tool_calls\"}]}";

        private static async Task UsageArchive()
        {
            string folder = Path.Combine(Path.GetTempPath(), "jmr-usage-fixture-" + Guid.NewGuid().ToString("N"));
            Guid owner = Guid.NewGuid(), profile = Guid.NewGuid();
            var when = DateTimeOffset.UtcNow;
            var row = new LlmConnectionUsage(Guid.NewGuid(), "隔离连接", "fixture-model", new LlmUsageTotals().Add(new LlmUsageSample(300, 40)).Add(null));
            var other = new LlmConnectionUsage(Guid.NewGuid(), "另一个连接", "fixture-other", new LlmUsageTotals().Add(new LlmUsageSample(190, 25)));
            try
            {
                string path = Path.Combine(folder, "JueMingRData", "Llm", "history", owner.ToString("N"), profile.ToString("N") + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "{\"format\":\"JueMingR.Llm.PublicHistory\",\"version\":1,\"entries\":[{\"id\":\"" + Guid.NewGuid() +
                    "\",\"kind\":\"user\",\"text\":\"旧记录\",\"time\":\"" + when.ToString("O", CultureInfo.InvariantCulture) + "\"}]}");
                using (var store = new LlmFileStore(folder))
                {
                    var fresh = await store.LoadChatArchiveAsync(owner, Guid.NewGuid()).ConfigureAwait(false);
                    Require(fresh.Usage.Total.Requests == 0 && !fresh.Usage.PriorUsageUnknown, "a truly new chat still has known zero usage");
                    var imported = await store.LoadChatArchiveAsync(owner, profile).ConfigureAwait(false);
                    Require(imported.Entries.Single().Text == "旧记录" && imported.Usage.TrackingStartedAt == null &&
                        imported.Usage.Total.Total == null && imported.Usage.PriorUsageUnknown, "v1 visible history marks missing prior accounting");
                    await store.SaveChatArchiveAsync(owner, profile, imported).ConfigureAwait(false);
                    var retained = await store.LoadChatArchiveAsync(owner, profile).ConfigureAwait(false);
                    Require(File.ReadAllText(path).Contains("\"version\":2") && retained.Usage.PriorUsageUnknown && retained.Usage.TrackingStartedAt == null,
                        "version 2 can persist the unknown period even before a new request");
                    await store.SaveChatArchiveAsync(owner, profile, new LlmChatArchive(Array.Empty<LlmHistoryEntry>(),
                        new LlmChatUsage(when, other, new[] { row, other }, retained.Usage.PriorUsageUnknown))).ConfigureAwait(false);
                }
                using (var store = new LlmFileStore(folder))
                {
                    var loaded = await store.LoadChatArchiveAsync(owner, profile).ConfigureAwait(false);
                    Require(loaded.Entries.Count == 0 && loaded.Usage.Total.Total == 555 && loaded.Usage.Total.UnknownRequests == 1 && loaded.Usage.PriorUsageUnknown &&
                        loaded.Usage.Latest.Total == 215 && loaded.Usage.LatestConnection.ConnectionId == other.ConnectionId,
                        "connection totals survive history pruning and reopen");
                    await store.ClearHistoryAsync(owner, profile).ConfigureAwait(false);
                    var cleared = await store.LoadChatArchiveAsync(owner, profile).ConfigureAwait(false);
                    Require(cleared.Usage.Total.Requests == 0 && !cleared.Usage.PriorUsageUnknown,
                        "clearing the archive clears accounting and the prior unknown period at the same atomic boundary");
                }
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }
    }
}
