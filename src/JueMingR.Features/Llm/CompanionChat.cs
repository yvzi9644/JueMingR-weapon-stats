using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Platform.Llm;

namespace JueMingR.Features.Llm
{
    public static class CompanionChat
    {
        private static readonly LlmToolDefinition[] TestTools =
        {
            new LlmToolDefinition("check_connection", "Return a local connection test marker.",
                "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}")
        };
        public const string OneToolGameLimit =
            "一次工具调用可以查询游戏信息。受理新行动至少需要两次，先判读委托，再提交方案。";

        // Keep a completed assistant tool group and ALL its results together.
        // The caller commits the working wire segment only on normal completion.
        public static async Task<LlmTurn> RunAsync(ILlmTransport transport, LlmConnectionSnapshot connection,
            string instructions, List<LlmMessage> wire, IReadOnlyList<LlmToolDefinition> tools,
            Func<LlmToolCall, CancellationToken, Task<LlmToolResult>> execute, Action<string> text,
            CancellationToken cancellation, string unavailableReason = null, string originalText = null,
            Action<LlmChatProgress> progress = null, Action<LlmUsageSample> usage = null,
            IReadOnlyList<LlmHistoryEntry> pendingFacts = null, Action<IReadOnlyList<LlmHistoryEntry>> deliveredFacts = null,
            Func<string> recoverFormatProgress = null, long? previousInputTokens = null,
            Func<bool> recoverActionFormat = null,
            Func<IReadOnlyList<LlmToolDefinition>, IReadOnlyList<LlmToolDefinition>> selectTools = null,
            Func<bool> recoverPendingAction = null, Guid processId = default, Func<bool> hostAdmitted = null,
            bool trustedRuntimeEvent = false, SemaphoreSlim network = null, int? providerBudgetSeconds = null,
            Action<Action> sendAdmission = null)
        {
            int remaining = Math.Max(0, connection.MaxToolCalls);
            int maxTurns = connection.MaxModelTurns;
            tools = CanOfferGameTools(connection) ? tools : Array.Empty<LlmToolDefinition>();
            int closedCount = wire.Count != 0 && wire[wire.Count - 1].Kind == LlmMessageKind.User ? wire.Count - 1 : wire.Count;
            int dispatched = 0;
            int compactions = 0;
            int stalledRounds = 0;
            long? actualInput = previousInputTokens;
            bool suppressedMarkup = false;
            bool correctingAction = false, correctedAction = false, correctingPendingEffect = false;
            bool stalledProposalUsed = false;
            string notice = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var seenFacts = new HashSet<string>(StringComparer.Ordinal);
            var seenCorrections = new HashSet<string>(StringComparer.Ordinal);
            var restoredFacts = new HashSet<string>(StringComparer.Ordinal);
            var observed = new List<(int Priority, string Text)>();
            var diagnostics = new List<LlmExchangeDiagnostic>(8);
            var diagnosticSettings = connection.CopySettings();
            TimeSpan providerBudget = TimeSpan.FromSeconds(providerBudgetSeconds ?? 0);
            bool singleToolPlayerTurn = selectTools != null && connection.MaxToolCalls == 1;
            string playerText = trustedRuntimeEvent ? null : originalText;
            pendingFacts = pendingFacts ?? Array.Empty<LlmHistoryEntry>();
            void Publish(long size, int turns) => progress?.Invoke(new LlmChatProgress(size, connection.InputBudget,
                turns, maxTurns, connection.MaxToolCalls - remaining, connection.MaxToolCalls, compactions,
                actualInput, connection.ContextWindowTokens, suppressedMarkup, diagnostics.ToArray()));
            LlmTurn Recover(string message, string prose = null)
            {
                string verified = recoverFormatProgress?.Invoke();
                string reply = string.IsNullOrWhiteSpace(prose) ? verified :
                    string.IsNullOrWhiteSpace(verified) ? prose.Trim() : prose.Trim() + "\n\n" + verified;
                return FinishLocally(wire, closedCount, dispatched, message, reply);
            }
            for (int round = 0; round < maxTurns; round++)
            {
                cancellation.ThrowIfCancellationRequested();
                var availableTools = selectTools?.Invoke(tools) ?? tools;
                bool pendingAction = recoverPendingAction?.Invoke() == true;
                bool stalled = stalledRounds >= 2;
                bool stalledProposal = stalled && !stalledProposalUsed && pendingAction && remaining > 0;
                if (stalledProposal)
                {
                    var proposalTools = availableTools.Where(tool => IsProposalTool(tool.Name)).ToArray();
                    stalledProposal = proposalTools.Length != 0;
                    if (stalledProposal) availableTools = proposalTools;
                }
                const string stalledReason = "连续查询没有得到新资料，请根据已核实的回执回答。";
                string limit = availableTools.Count == 0
                    ? unavailableReason ?? GameToolsUnavailable(connection) ?? "本轮没有可用的游戏工具。"
                    : remaining == 0 ? singleToolPlayerTurn ? OneToolGameLimit : "已达到本轮工具调用次数上限。"
                    : stalledProposalUsed || stalled && !stalledProposal ? stalledReason
                    : round + 1 == maxTurns && !pendingAction ? "已达到本轮模型往返次数上限。" : null;
                // Preserve the schema and completed tool pairs for private
                // reasoning replay. Text-only intent never grants execution.
                string requestInstructions = limit == null ? instructions : instructions + "\n请只用文字回复。当前不接受工具调用。" + limit;
                if (limit == null && singleToolPlayerTurn)
                    requestInstructions += "\n" + OneToolGameLimit;
                bool correctionRound = correctingAction || stalledProposal;
                if (stalledProposal)
                {
                    // One bounded proposal with the facts already delivered.
                    // This offer cannot turn more repeated reads into progress.
                    stalledProposalUsed = correctedAction = true;
                    requestInstructions += "\n连续查询没有得到新资料。请使用目前已经核实的事实提交明确委托的结构化方案，或用文字说明仍缺什么。";
                }
                else if (correctionRound && limit == null)
                    requestInstructions += correctingPendingEffect
                        ? "\n当前委托还有行动未受理。若已有可执行方案，请使用当前结构化工具。条件不足时说明实际缺项，已经受理的动作无需再提交。"
                        : "\n上次工具格式无效。这次请用接口的结构化工具字段。依据当前消息的明确委托或游戏已受理的目标，使用本次提供的工具；缺少必要信息时说明该条件。不要在正文写工具标记，已经受理的动作不得再提交。";
                correctingAction = false;
                correctingPendingEffect = false;
                var request = new LlmRequest(requestInstructions, wire, availableTools, textOnly: limit != null, playerText: playerText);
                long size = MeasureRequest(transport, connection, request);
                bool fits = Fits(request, size, connection);
                if (originalText != null && (wire.Count > 1 || pendingFacts.Count != 0 && !fits) &&
                    (!fits || size > connection.InputBudget - Math.Min(960, connection.InputBudget / 10)))
                {
                    request = Compact(transport, connection, requestInstructions, wire, availableTools, limit != null,
                        originalText, playerText, pendingFacts, observed, out size);
                    closedCount = 0;
                    ++compactions;
                    fits = Fits(request, size, connection);
                }
                if (!fits && originalText != null)
                {
                    if (correctionRound) return Recover("本轮上下文余量不足，无法再纠正工具格式。");
                    const string textOnly = "本轮上下文余量只允许文字收尾。";
                    request = Compact(transport, connection, instructions + "\n" + textOnly, wire, Array.Empty<LlmToolDefinition>(),
                        true, originalText, playerText, pendingFacts, observed, out size);
                    closedCount = 0;
                    ++compactions;
                    limit = textOnly;
                    fits = Fits(request, size, connection);
                }
                request.ReportLocalToolLimit(limit);
                LlmTurn turn = null;
                void RecordExchange(int sent, int rejected, bool replace)
                {
                    var record = new LlmExchangeDiagnostic(processId, connection.Id, round + 1, diagnosticSettings.Protocol,
                        diagnosticSettings.Stream, request.WasSent, !request.TextOnly, request.ToolLimitReason, request.AdvertisedToolCount,
                        request.WireToolsDisabled, request.Completion, request.SuppressedToolMarkup || turn?.SuppressedToolMarkup == true,
                        sent, rejected, hostAdmitted?.Invoke() == true);
                    if (replace) diagnostics[diagnostics.Count - 1] = record;
                    else
                    {
                        if (diagnostics.Count == 8) diagnostics.RemoveAt(0);
                        diagnostics.Add(record);
                    }
                }
                Publish(size, round);
                if (!fits)
                {
                    RecordExchange(0, 0, replace: false);
                    Publish(size, round);
                    return Recover(request.ExceedsModelWindow ? "为回复预留空间后，本轮输入超过模型窗口。" :
                        "本轮输入达到" + (connection.HasManualInputBudget ? "你设定的长度预算。" : "本地请求长度上限。") +
                        "最小请求需要 " + size + " / " + connection.InputBudget + " 个 UTF-16 单位。");
                }
                string malformed = null;
                try
                {
                    // Only acquisition and the provider exchange spend the background network deadline.
                    // A decoded tool proposal can wait for the game thread under its own identity.
                    using (var deadline = providerBudgetSeconds.HasValue ? CancellationTokenSource.CreateLinkedTokenSource(cancellation) : null)
                    {
                        var clock = deadline == null ? null : Stopwatch.StartNew();
                        if (deadline != null)
                        {
                            if (providerBudget <= TimeSpan.Zero)
                                throw new LlmException(LlmFailure.Timeout, "后台模型请求已用完本轮网络时限。");
                            deadline.CancelAfter(providerBudget);
                        }
                        var requestToken = deadline?.Token ?? cancellation;
                        try
                        {
                            if (network != null) await network.WaitAsync(requestToken).ConfigureAwait(false);
                            try
                            {
                                requestToken.ThrowIfCancellationRequested();
                                request.SendAdmission = sendAdmission;
                                var exchange = transport is ILlmRequestMeter
                                    ? transport.CompleteAsync(connection, request, text, requestToken)
                                    : request.StartSend(() =>
                                    {
                                        request.MarkSent();
                                        return transport.CompleteAsync(connection, request, text, requestToken);
                                    });
                                turn = await exchange.ConfigureAwait(false);
                            }
                            finally { network?.Release(); }
                        }
                        catch (OperationCanceledException) when (deadline?.IsCancellationRequested == true && !cancellation.IsCancellationRequested)
                        { throw new LlmException(LlmFailure.Timeout, "后台模型请求已用完本轮网络时限。"); }
                        finally { if (clock != null) providerBudget -= clock.Elapsed; }
                    }
                }
                catch (LlmException error) when (request.WasSent &&
                    (error.Failure == LlmFailure.Protocol || error.Failure == LlmFailure.Incomplete))
                {
                    malformed = error.Message;
                }
                finally
                {
                    if (request.WasSent)
                    {
                        var reported = turn?.Usage ?? request.ReportedUsage;
                        actualInput = reported?.Input;
                        suppressedMarkup = request.SuppressedToolMarkup || turn?.SuppressedToolMarkup == true;
                        usage?.Invoke(reported);
                    }
                    RecordExchange(0, 0, replace: false);
                    Publish(size, round + (request.WasSent ? 1 : 0));
                }
                cancellation.ThrowIfCancellationRequested();
                if (malformed == null && limit == null && turn.SuppressedToolMarkup && turn.ToolCalls.Count == 0)
                    malformed = "模型把工具调用写进了正文，这段回复未提供可执行的工具调用。";
                if (malformed == null && limit == null &&
                    (turn.ToolCalls.Any(call => String.IsNullOrWhiteSpace(call.Id) ||
                        call.Arguments == null || seen.Contains(call.Id)) ||
                     turn.ToolCalls.Select(call => call.Id).Distinct(StringComparer.Ordinal).Count() != turn.ToolCalls.Count))
                    malformed = "模型返回的工具参数或调用编号不完整，游戏没有执行这批调用。";
                if (malformed != null)
                {
                    var completion = request.Completion?.State;
                    bool canCorrect = (completion == null || completion == LlmCompletionState.Open || completion == LlmCompletionState.Invalid ||
                        completion == LlmCompletionState.Complete) && remaining > 0 && recoverActionFormat?.Invoke() == true;
                    // Do not retain a malformed assistant block. Retry only
                    // where another tools-enabled exchange already fits the limits.
                    if (!correctedAction && canCorrect && limit == null && round + 2 < maxTurns)
                    {
                        correctingAction = correctedAction = true;
                        continue;
                    }
                    return Recover(limit == null ? malformed : limit + malformed, turn?.Text);
                }
                if (turn.ToolCalls.Count == 0)
                {
                    if (limit == null && !correctedAction && round + 2 < maxTurns && recoverPendingAction?.Invoke() == true)
                    {
                        correctingPendingEffect = true;
                        correctingAction = correctedAction = true;
                        continue;
                    }
                    if (request.WasSent)
                    {
                        // A measured candidate or a locally closed segment
                        // does not acknowledge prior facts. Use the user
                        // text attached to the actual closing exchange.
                        var delivered = request.Messages.LastOrDefault(message => message.Kind == LlmMessageKind.User)?.RecoveryFacts;
                        if (delivered?.Count > 0) deliveredFacts?.Invoke(delivered);
                    }
                    if (limit != null && turn.SuppressedToolMarkup)
                        return Recover(limit + "回复中的工具标记已过滤。", turn.Text);
                    wire.Add(LlmMessage.Assistant(turn));
                    if (singleToolPlayerTurn && remaining == 0 && recoverPendingAction?.Invoke() == true)
                        notice = OneToolGameLimit;
                    return notice == null ? turn : new LlmTurn(turn.Text, turn.ToolCalls, turn.WireJson, notice, turn.Usage);
                }
                if (limit != null)
                    return Recover(limit + "模型提出的额外工具调用未执行。", turn.Text);
                foreach (var call in turn.ToolCalls) seen.Add(call.Id);

                var results = new List<LlmToolResult>(turn.ToolCalls.Count);
                int dispatchedBeforeGroup = dispatched;
                int rejectedByHost = 0;
                try
                {
                    foreach (var call in turn.ToolCalls)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (remaining == 0)
                        {
                            notice = (singleToolPlayerTurn ? OneToolGameLimit : "已达到本轮工具调用次数上限。") + "超出的调用未执行。";
                            results.Add(new LlmToolResult(call.Id, "rejected：" + notice, true));
                            continue;
                        }
                        remaining--;
                        if (!Offered(availableTools, call.Name))
                        {
                            results.Add(new LlmToolResult(call.Id, "rejected：模型请求了本轮未提供的工具。", true));
                            continue;
                        }
                        dispatched++;
                        var result = await execute(call, cancellation).ConfigureAwait(false);
                        results.Add(result);
                        if (result.IsError) rejectedByHost++;
                        RememberOfficialResult(observed, call.Name, result);
                    }
                }
                finally
                {
                    RecordExchange(dispatched - dispatchedBeforeGroup, rejectedByHost, replace: true);
                    Publish(size, round + 1);
                }
                wire.Add(LlmMessage.Assistant(turn));
                wire.Add(LlmMessage.ToolResults(results));
                // The ID is correlation data, not progress. Host classification
                // covers empty/repeated aliases; compare remaining facts across rounds.
                bool progressed = false;
                var visibleFacts = new HashSet<string>(request.Messages.Where(message => message.Results != null)
                    .SelectMany(message => message.Results).Select(result => result.FactIdentity)
                    .Where(identity => identity != null), StringComparer.Ordinal);
                foreach (var result in results)
                {
                    if (result.IsError)
                    {
                        if (result.CorrectionIdentity != null) progressed |= seenCorrections.Add(result.CorrectionIdentity);
                        continue;
                    }
                    if (result.FactIdentity != null)
                    {
                        // An evicted full result may restore one useful opportunity
                        // in a run. Asking repeatedly in the same segment advances none.
                        bool missing = visibleFacts.Add(result.FactIdentity);
                        progressed |= seenFacts.Add(result.FactIdentity) || result.EvidenceChanged ||
                            missing && restoredFacts.Add(result.FactIdentity);
                    }
                    else if (!result.Repeated && !String.IsNullOrWhiteSpace(result.RecoveryFact ?? result.Output))
                    {
                        bool newFact = seenFacts.Add((result.RecoveryFact ?? result.Output).Trim());
                        progressed |= newFact || result.EvidenceChanged;
                    }
                }
                stalledRounds = progressed ? 0 : stalledRounds + 1;
            }
            return Recover("已达到本轮模型往返次数上限。");
        }

        private static bool Fits(LlmRequest request, long size, LlmConnectionSnapshot connection) =>
            size <= connection.InputBudget && !request.ExceedsModelWindow;

        private static bool IsProposalTool(string name) => name == "start_local_task" || name == "interpret_goal" ||
            name == "revise_goal_travel" || name == "recall_via_owner" ||
            name == "submit_task" || name == "execute_operation" || name == "submit_strategy";

        private static void RememberOfficialResult(List<(int Priority, string Text)> facts, string name, LlmToolResult result)
        {
            string fact = result.RecoveryFact ?? result.Output;
            if (String.IsNullOrWhiteSpace(fact)) return;
            if (fact.Length > 740) fact = fact.Substring(0, 739) + "…";
            fact = name + " · " + fact;
            if (facts.Any(entry => entry.Text == fact)) return;
            int priority = name == "list_capabilities" || name == "describe_capability" || result.Repeated ? 0 :
                name.StartsWith("observe_", StringComparison.Ordinal) || name.StartsWith("find_", StringComparison.Ordinal) ||
                name.StartsWith("query_", StringComparison.Ordinal) ? 1 : 2;
            if (facts.Count >= 32)
            {
                var weakest = facts.Min(entry => entry.Priority);
                if (weakest > priority) return;
                facts.RemoveAt(facts.FindIndex(entry => entry.Priority == weakest));
            }
            facts.Add((priority, fact));
        }

        private static LlmRequest Compact(ILlmTransport transport, LlmConnectionSnapshot connection, string instructions,
            List<LlmMessage> wire, IReadOnlyList<LlmToolDefinition> tools, bool textOnly, string original, string playerText,
            IReadOnlyList<LlmHistoryEntry> pendingFacts, List<(int Priority, string Text)> facts, out long size)
        {
            // Never split an assistant response (especially signed thinking)
            // from any of its results. A fresh segment starts with the intact
            // player message and factual local observations instead.
            var lastPair = wire.Count >= 3 && wire[wire.Count - 1].Kind == LlmMessageKind.ToolResults &&
                wire[wire.Count - 2].Kind == LlmMessageKind.Assistant
                ? wire.Skip(wire.Count - 2).ToArray() : Array.Empty<LlmMessage>();
            wire.Clear();
            string header = original + "\n\n[本机回执，仅作事实。沿用本条消息的发送位置和授权。切勿重复已处理的动作。]";
            var kept = new List<(string Text, LlmHistoryEntry Prior)>();
            wire.Add(LlmMessage.User(original));
            var request = new LlmRequest(instructions, wire, tools, textOnly, playerText);
            size = MeasureRequest(transport, connection, request);
            int available = (int)Math.Max(0, Math.Min(3000, connection.InputBudget - size - (header.Length - original.Length) - 180));
            // These entries may be the only copy left after UI history
            // pruning. Keep complete prior receipts ahead of new recaps.
            void Keep(string line, LlmHistoryEntry prior = null)
            {
                if (line.Length + 1 > available) return;
                kept.Add((line, prior));
                available -= line.Length + 1;
            }
            for (int index = pendingFacts.Count - 1; index >= 0; index--)
                Keep(pendingFacts[index].Kind + "：" + pendingFacts[index].Text, pendingFacts[index]);
            foreach (int index in Enumerable.Range(0, facts.Count).OrderByDescending(index => facts[index].Priority)
                .ThenByDescending(index => index))
                Keep(facts[index].Text);
            while (kept.Count != 0)
            {
                var user = LlmMessage.User(header + "\n" + String.Join("\n", kept.Select(entry => entry.Text)),
                    kept.Where(entry => entry.Prior != null).Select(entry => entry.Prior).ToArray());
                var candidate = new LlmRequest(instructions, new[] { user }, tools, textOnly, playerText);
                long candidateSize = MeasureRequest(transport, connection, candidate);
                if (Fits(candidate, candidateSize, connection))
                {
                    wire[0] = user;
                    request = candidate;
                    size = candidateSize;
                    break;
                }
                kept.RemoveAt(kept.Count - 1);
            }
            if (lastPair.Length != 0 && tools.Count != 0)
            {
                var withPair = new LlmRequest(instructions, wire.Concat(lastPair).ToArray(), tools, textOnly, playerText);
                long pairSize = MeasureRequest(transport, connection, withPair);
                if (Fits(withPair, pairSize, connection) && pairSize <= connection.InputBudget - Math.Min(240, connection.InputBudget / 16))
                {
                    wire.AddRange(lastPair);
                    size = pairSize;
                    return withPair;
                }
            }
            return request;
        }

        public static long MeasureRequest(ILlmTransport transport, LlmConnectionSnapshot connection, LlmRequest request) =>
            transport is ILlmRequestMeter meter ? meter.MeasureRequest(connection, request) :
                MeasureWire(request.Messages) + MeasureEnvelope(request.Instructions, request.Tools);

        private static bool Offered(IReadOnlyList<LlmToolDefinition> tools, string name)
        {
            foreach (var tool in tools)
                if (String.Equals(tool.Name, name, StringComparison.Ordinal)) return true;
            return false;
        }

        private static LlmTurn FinishLocally(List<LlmMessage> wire, int closedCount, int dispatched, string reason, string reply)
        {
            if (dispatched != 0) reason += "已处理的游戏请求以聊天中的查询和操作回执为准。";
            // Local text cannot impersonate a provider assistant block or its
            // private fields. Resume from earlier closed turns and public facts.
            wire.RemoveRange(closedCount, wire.Count - closedCount);
            return new LlmTurn(reply ?? "", Array.Empty<LlmToolCall>(), null, reason);
        }

        public static bool CanOfferGameTools(LlmConnectionSnapshot connection) => GameToolsUnavailable(connection) == null;

        public static bool CanStartAutomatically(LlmConnectionSnapshot connection)
        {
            switch (connection.Preset.Policy)
            {
                case "reference_only":
                case "interactive_tools_conditional":
                case "personal_interactive_conditional": return false;
                default: return true;
            }
        }

        public static string GameToolsUnavailable(LlmConnectionSnapshot connection)
        {
            if (!connection.GameActionsEnabled) return "当前模型连接已关闭游戏行动。";
            if (connection.MaxModelTurns < 2) return "模型往返次数设为 1，本轮仅聊天。";
            if (connection.MaxToolCalls < 1) return "工具调用次数设为 0，本轮仅聊天。";
            return null;
        }

        public static long MeasureWire(IEnumerable<LlmMessage> messages)
        {
            long size = 0;
            foreach (var message in messages)
            {
                size += message.Text?.Length ?? 0;
                if (message.Turn != null)
                {
                    size += message.Turn.WireJson?.Length ?? message.Turn.Text?.Length ?? 0;
                    if (message.Turn.WireJson == null)
                        foreach (var call in message.Turn.ToolCalls)
                            size += (call.Id?.Length ?? 0) + (call.Name?.Length ?? 0) + (call.ArgumentsJson?.Length ?? 0);
                }
                if (message.Results != null)
                    foreach (var result in message.Results)
                        size += (result.Id?.Length ?? 0) + (result.Output?.Length ?? 0);
            }
            return size;
        }

        // Counts UTF-16 text units as a local input estimate; it does not
        // predict service-provider tokens or exclude their encoding overhead.
        public static long MeasureEnvelope(string instructions, IReadOnlyList<LlmToolDefinition> tools)
        {
            long size = instructions?.Length ?? 0;
            foreach (var tool in tools) size += tool.Name.Length + tool.Description.Length + tool.SchemaJson.Length;
            return size;
        }

        public static async Task<LlmConnectionTest> TestToolsAsync(ILlmTransport transport,
            LlmConnectionSnapshot connection, CancellationToken token)
        {
            string unavailable = GameToolsUnavailable(connection);
            if (unavailable != null) return new LlmConnectionTest(unavailable, false);
            int executed = 0;
            var wire = new List<LlmMessage> { LlmMessage.User("Call check_connection once, then report its returned marker.") };
            var final = await RunAsync(transport, connection, "This is a connection test. Use the supplied test tool once.",
                wire, TestTools, (call, _) =>
                {
                    if (call.Name != "check_connection" || call.Arguments == null || call.Arguments.Count != 0 || executed != 0)
                        return Task.FromResult(new LlmToolResult(call.Id, "invalid test call", true));
                    executed++;
                    return Task.FromResult(new LlmToolResult(call.Id, "JMR_LOCAL_TOOL_OK", false));
                }, null, token).ConfigureAwait(false);
            bool succeeded = executed == 1 && final.LocalNotice == null && !String.IsNullOrWhiteSpace(final.Text);
            return new LlmConnectionTest(succeeded ? "连接测试的调用、回填和最终回复均已完成。" +
                (connection.MaxToolCalls == 1 ? OneToolGameLimit : "") :
                final.LocalNotice ?? "模型未完成测试工具闭环。", succeeded);
        }
    }
}
