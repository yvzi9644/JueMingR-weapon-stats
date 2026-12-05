using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private const string TaskIdField = "\"task_id\":{\"type\":\"string\"}";
        private const string OperationField = "\"operation\":{\"type\":\"string\",\"maxLength\":64}";
        private const string StepFields = OperationField + ",\"arguments\":{\"type\":\"object\"}," +
            "\"repeat\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":64}," +
            "\"condition\":{\"type\":\"object\",\"properties\":{" +
                "\"observation\":{\"type\":\"string\"},\"arguments\":{\"type\":\"object\"}," +
                "\"expected\":{\"type\":\"boolean\"},\"wait\":{\"type\":\"boolean\"},\"timeout_ticks\":{\"type\":\"integer\"}}," +
                "\"required\":[\"observation\"],\"additionalProperties\":false}," +
            "\"each\":{\"type\":\"array\",\"items\":{\"type\":\"object\"}}";
        private const string StepsField = "\"steps\":{\"type\":\"array\",\"maxItems\":32,\"items\":{\"type\":\"object\",\"properties\":{" +
            StepFields + "},\"required\":[\"operation\"],\"additionalProperties\":false}}";
        private const string EditStepsField = "\"steps\":{\"type\":\"array\",\"maxItems\":32,\"items\":{\"type\":\"object\"}}";

        private static readonly ChatCapability[] TaskChatTools =
        {
            Capability(ChatCapabilityKind.Observation, "list_capabilities", "List registered real game operations and observations. Use filter, offset and pagination.",
                "\"filter\":{\"type\":\"string\"},\"offset\":{\"type\":\"integer\",\"minimum\":0}"),
            Capability(ChatCapabilityKind.Observation, "describe_capability", "Read a registered operation's usage and typed parameter schema before planning.",
                OperationField, ",\"required\":[\"operation\"]"),
            Capability(ChatCapabilityKind.Action, "submit_task", "After an explicit player request, start a durable sequence of registered operations. " +
                "Use registered IDs and strong parameters. Steps may repeat, bind each member of a resolved set, or use conditions. Return status later with get_task.",
                "\"title\":{\"type\":\"string\",\"maxLength\":100}," + StepsField, ",\"required\":[\"title\",\"steps\"]"),
            Capability(ChatCapabilityKind.Control, "append_task", "Append future steps using submit_task's step shape.",
                TaskIdField + "," + EditStepsField, ",\"required\":[\"task_id\",\"steps\"]"),
            Capability(ChatCapabilityKind.Control, "replace_task_tail", "Replace future steps using submit_task's step shape. The current native action is preserved.",
                TaskIdField + "," + EditStepsField, ",\"required\":[\"task_id\",\"steps\"]"),
            Capability(ChatCapabilityKind.Control, "set_task_paused", "Pause or resume the identified task while retaining actual progress.",
                TaskIdField + ",\"paused\":{\"type\":\"boolean\"}", ",\"required\":[\"task_id\",\"paused\"]"),
            Capability(ChatCapabilityKind.Action, "execute_operation", "Execute a single registered operation through the same task admission path.",
                "\"title\":{\"type\":\"string\",\"maxLength\":100}," + OperationField + ",\"arguments\":{\"type\":\"object\"}",
                ",\"required\":[\"title\",\"operation\"]"),
            Capability(ChatCapabilityKind.Observation, "observe_game", "Read a registered live observation using its typed parameters. This does not replace the current task.",
                OperationField + ",\"arguments\":{\"type\":\"object\"}", ",\"required\":[\"operation\"]"),
            Capability(ChatCapabilityKind.Observation, "get_task", "Read actual task status and recent real native operation outcomes.", TaskIdField),
            Capability(ChatCapabilityKind.Control, "stop_task", "Stop an existing task and retire actions that have not reached a native consumer.", TaskIdField)
        };

        private static readonly IReadOnlyDictionary<string, object> NoOperationArguments = new Dictionary<string, object>();
        private readonly ConditionalWeakTable<ChatRun,Dictionary<string,string>> capabilityQueries =
            new ConditionalWeakTable<ChatRun,Dictionary<string,string>>();

        private CompanionTaskIdentity TaskIdentity(ChatBoundary boundary) => new CompanionTaskIdentity(boundary.Owner, boundary.Profile,
            boundary.WorldSession, boundary.Activation, boundary.DataEpoch);

        private bool DispatchChatTaskTool(ChatCommand command)
        {
            var args = command.Call.Arguments;
            var run = command.Run;
            var identity = TaskIdentity(run.Boundary);
            switch (command.Call.Name)
            {
                case "list_capabilities":
                    if (!ChatFields(args, "filter", "offset") || !ChatString(args, "filter", 48, out var filter) ||
                        !ReadChatInt(args, "offset", 0, 0, 1000, out int offset)) break;
                    var capabilities = ChatCapabilities().Values.Where(row => run.ResumeGoal == null || row.VisibleWhileContinuing).Select(row => row.Tool).Where(tool => String.IsNullOrEmpty(filter) ||
                        tool.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tool.Description.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || LocalTaskLabel(tool.Name).Contains(filter))
                        .Select(tool=>tool.Name+LocalTaskLabel(tool.Name)).Concat(GetTaskCapabilities().Any(tool=>tool.Name=="world_use") ?
                            WorldActions.Where(action=>MatchesWorldAction(action.Id,action.Label,filter))
                                .Select(action=>"world_use/"+action.Id+" · "+action.Label) : Enumerable.Empty<string>()).ToArray();
                    CompleteCapabilityQuery(command,"list:"+(filter??"")+":"+offset,
                        "已登记 " + capabilities.Length + " 个匹配入口。\n" + String.Join("\n",capabilities.Skip(offset).Take(10))+
                        (offset+10<capabilities.Length?"\n下一页 offset="+(offset+10):""),"查看已登记的游戏能力。");
                    return true;
                case "describe_capability":
                    if (!ChatFields(args, "operation") || !ChatString(args, "operation", 64, out var requested) || requested == null) break;
                    var actionInfo = WorldActions.FirstOrDefault(action=>requested=="world_use/"+action.Id ||
                        action.Id==requested || action.Label.Split('、').Contains(requested));
                    var entry = ChatCapabilities().Values.FirstOrDefault(value => value.Tool.Name == (actionInfo.Id!=null?"world_use":requested) ||
                        actionInfo.Id==null && LocalTaskLabel(value.Tool.Name)==" · "+requested);
                    var capability = entry?.Tool;
                    if (capability == null)
                        RejectChatTool(command, "没有登记该能力。使用 list_capabilities 查找当前候选。");
                    else if (run.ResumeGoal != null && !entry.VisibleWhileContinuing)
                        RejectChatTool(command, "后台只能观察或提交当前目标剩余的原版步骤。");
                    else
                    {
                        string label=capability.Name+(actionInfo.Id==null?LocalTaskLabel(capability.Name):"/"+actionInfo.Id+" · "+actionInfo.Label);
                        string details=actionInfo.Id==null?capability.Description:actionInfo.Requirements+" 参数 action="+actionInfo.Id+"。";
                        if (actionInfo.Id=="mine" && actors.TryGetValue(run.Boundary.Profile,out var workActor))
                        {
                            int pick=0;
                            for(int slot=0;slot<CompanionBehavior.MainInventorySlots;slot++)
                            {
                                var item=workActor.Body.inventory[slot];
                                if (item.pick>pick && SupplyAdmitted(workActor,workActor.Body.inventory,0,slot,ownsSelected:slot==workActor.Body.selectedItem)) pick=item.pick;
                            }
                            details += pick>0?" 当前已可选镐力最高为 "+pick+"，还需根据所选矿物检查可挖条件。":" 当前队友没有可用的镐力工具。";
                        }
                        CompleteCapabilityQuery(command,"describe:"+capability.Name+":"+actionInfo.Id,
                            entry.Details(run.ResumeGoal != null) + (actionInfo.Id == null ? "" : "\n" + details),"查看 "+label+" 的原生执行条件。");
                    }
                    return true;
                case "get_task":
                case "stop_task":
                    if (!ChatFields(args, "task_id") || !ReadTaskGuid(args, out var taskId)) break;
                    if (command.Call.Name == "get_task")
                    {
                        var current = CurrentGoalTask(run.Conversation, GetTask(run.Boundary.Owner, run.Boundary.Profile, taskId));
                        if (current != null) RememberStatusBasis(run, current);
                        ReadChatTaskStatus(command, current);
                    }
                    else
                    {
                        if (!ReadBoundTaskControl(run, taskId, out var boundStop))
                        { RejectChatTool(command, "发话时的任务已变化。请先查看当前任务。", code: "goal_stale"); return true; }
                        // A direct refusal of the pending departure targets
                        // that offer even if a different admitted job is live.
                        if (!taskId.HasValue && run.Proposal != null && run.Authority.DeclinesDeparture)
                            boundStop = null;
                        bool cancelledPending = !boundStop.HasValue && run.PendingGoalAtSend?.Cancelled == false &&
                            ReferenceEquals(run.PendingGoalAtSend, run.Conversation.PendingGoal);
                        if (cancelledPending) CancelUnstartedGoal(run.Conversation, "玩家已停止这次委托，队友还没出发。");
                        if (!boundStop.HasValue && run.Proposal != null && !run.Proposal.DepartureDeclined)
                        {
                            run.Proposal.DepartureDeclined = true;
                            const string cancelled = "这次调查已取消，队友还没出发。";
                            MarkChatEffectAccepted(run);
                            CompleteChatQuery(command, cancelled);
                            return true;
                        }
                        var stopped = boundStop.HasValue ? StopTask(run.Boundary.Owner, run.Boundary.Profile, boundStop) : null;
                        if (stopped != null && stopped.State != "rejected") run.Conversation.ControlEpoch++;
                        if (cancelledPending || stopped != null && stopped.State != "rejected") MarkChatEffectAccepted(run);
                        if (cancelledPending && stopped == null)
                        {
                            CompleteChatQuery(command, "已取消，还未出发。");
                            return true;
                        }
                        CompleteChatTaskQuery(command, stopped, error: stopped == null || stopped.State == "rejected");
                    }
                    return true;
                case "observe_game":
                    if (!ChatFields(args, "operation", "arguments") || !ChatString(args, "operation", 64, out var observedId) ||
                        String.IsNullOrWhiteSpace(observedId) || !ReadTaskArguments(args, out var observedArgs)) break;
                    var outcome = ReadChatTaskObservation(identity, observedId, observedArgs, run.Anchor);
                    if (observedId == "query_sites" && actors.TryGetValue(run.Boundary.Profile, out var observingActor))
                        RememberChatSiteLookup(run, observingActor, outcome);
                    CompleteChatQuery(command, outcome.State + " · " + outcome.Detail +
                        (String.IsNullOrEmpty(outcome.Value) ? "" : " · 引用 " + outcome.Value), PlayerChatFact(outcome.Detail),
                        error: outcome.State == "rejected" || outcome.State == "failed",
                        evidence: NativeObservationEvidence(observedId, outcome));
                    return true;
                case "execute_operation":
                    if (!ChatFields(args, "title", "operation", "arguments") ||
                        !ChatString(args, "title", 100, out var oneTitle) || String.IsNullOrWhiteSpace(oneTitle) ||
                        !ChatString(args, "operation", 64, out var once) || String.IsNullOrWhiteSpace(once) ||
                        !ReadTaskArguments(args, out var oneArguments)) break;
                    SubmitChatTask(command, identity, oneTitle, new[] { new CompanionTaskStep(once, oneArguments) });
                    return true;
                case "submit_task":
                    if (!ChatFields(args, "title", "steps") || !ChatString(args, "title", 100, out var title) ||
                        String.IsNullOrWhiteSpace(title) || !ReadTaskSteps(args, out var steps)) break;
                    SubmitChatTask(command, identity, title, steps);
                    return true;
                case "append_task":
                case "replace_task_tail":
                    if (!ChatFields(args, "task_id", "steps") || !ReadTaskGuid(args, out var existing) || !existing.HasValue ||
                        !ReadTaskSteps(args, out var extra)) break;
                    if (!ReadBoundTaskControl(run, existing, out _))
                    { RejectChatTool(command, "发话时的任务已变化。请先查看当前任务。", code: "goal_stale"); return true; }
                    if (run.Conversation.Goal?.TaskId == existing.Value)
                    { RejectChatTool(command, "此任务属于已登记的目标。请通过 revise 保留已结算进度并登记调整。"); return true; }
                    if (!PlayerAllowsPlan(run, extra))
                    { RejectChatTool(command, ChatAuthority.Denied, code: "player_effect"); return true; }
                    string appendKey = command.Call.Name + ":" + existing.Value.ToString("N") + ":" + PlanFingerprint(extra);
                    if (run.SubmittedPlans.TryGetValue(appendKey, out _))
                    {
                        var saved = GetTask(run.Boundary.Owner, run.Boundary.Profile, existing);
                        CompleteChatTaskQuery(command, saved, show: false, readback: true);
                    }
                    else
                    {
                        if (RejectRepeatedChatWrite(command)) return true;
                        if (!AuthorizeChatPlan(run, extra, out var cost, out var authorizedAnchor)) { RejectChatTool(command, cost.Denial); return true; }
                        var updated = command.Call.Name == "append_task" ? AppendTask(identity, existing.Value, extra, authorizedAnchor)
                            : ReplaceTaskTail(identity, existing.Value, extra, authorizedAnchor);
                        if (updated != null && updated.State != "rejected")
                        {
                            run.SubmittedPlans.Add(appendKey, existing.Value);
                            run.Authority.Commit(cost);
                            MarkChatEffectAccepted(run);
                        }
                        CompleteChatTaskQuery(command, updated, error: updated == null || updated.State == "rejected");
                    }
                    return true;
                case "set_task_paused":
                    if (!ChatFields(args, "task_id", "paused") || !ReadTaskGuid(args, out var pauseId) || !pauseId.HasValue ||
                        !ChatBool(args, "paused", out bool? paused) || !paused.HasValue) break;
                    if (run.Semantics?.Binds("set_task_paused", args, 1, "paused") != true ||
                        !ReadBoundTaskControl(run, pauseId, out var boundPause) || !boundPause.HasValue)
                    { RejectChatTool(command, "请按本条判读调整发话时的任务。若任务已变化，请先查看当前进度。", code: "goal_stale"); return true; }
                    bool changed = SetChatTaskPaused(run.Boundary.Owner, run.Boundary.Profile, boundPause.Value, paused.Value);
                    if (changed) MarkChatEffectAccepted(run);
                    var state = CurrentGoalTask(run.Conversation, GetTask(run.Boundary.Owner, run.Boundary.Profile, pauseId));
                    CompleteChatTaskQuery(command, state, error: !changed);
                    return true;
                default: return false;
            }
            RejectChatTool(command, "任务参数不完整或超出范围。");
            return true;
        }

        private bool ReadBoundTaskControl(ChatRun run, Guid? requested, out Guid? task)
        {
            task = null;
            if (run.ResumeGoal != null || run.Conversation.ControlEpoch != run.StartingControlEpoch ||
                requested.HasValue && requested.Value != run.TaskAtSend) return false;
            var current = CurrentGoalTask(run.Conversation);
            if (run.TaskAtSend == Guid.Empty)
                return current == null || !CanStopTask(run.Boundary.Owner, run.Boundary.Profile, current.TaskId);
            if (current?.TaskId != run.TaskAtSend || !CanStopTask(run.Boundary.Owner, run.Boundary.Profile, run.TaskAtSend))
                return false;
            task = run.TaskAtSend;
            return true;
        }

        private static bool MatchesWorldAction(string id,string label,string filter) => String.IsNullOrEmpty(filter) ||
            id.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0 || label.Contains(filter) ||
            ("world_use/"+id).IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0;

        private static string LocalTaskLabel(string name)
        {
            switch(name)
            {
                case "clear_area": return " · 半径清场";
                case "mine_area": return " · 区域采矿";
                case "observe_tiles": return " · 查看地形";
                case "observe_npcs": return " · 查看生物";
                case "observe_settings": return " · 查看队友设置";
                case "move_to": return " · 前往地点";
                case "stand_by": return " · 原地待命";
                case "follow_owner": return " · 跟随主人";
                default: return "";
            }
        }

        private void CompleteCapabilityQuery(ChatCommand command, string key, string text, string summary, string factValue = null)
        {
            var seen=capabilityQueries.GetOrCreateValue(command.Run);
            string evidence = factValue ?? text;
            bool repeated = seen.TryGetValue(key, out var old) && String.Equals(evidence, old, StringComparison.Ordinal);
            seen[key] = evidence;
            // Full details must survive re-discovery even when the earlier tool pair
            // was evicted. The runner owns visibility and stagnation independently.
            command.Reply.TrySetResult(new LlmToolResult(command.Call.Id, text,
                recoveryFact: ShortChatFact(summary ?? key), repeated: repeated, evidenceChanged: !repeated,
                factIdentity: key));
        }

        private void SubmitChatTask(ChatCommand command, CompanionTaskIdentity identity, string title,
            IReadOnlyList<CompanionTaskStep> steps, ChatGoal siteGoal = null, FishingAnchor? siteAnchor = null, ChatSource? exactItem = null)
        {
            var run = command.Run;
            var chat = run.Conversation;
            if (run.RevisedGoal)
            {
                var snapshot = CurrentGoalTask(chat);
                CompleteChatTaskQuery(command, snapshot, show: false);
                return;
            }
            if (!BindChatFishingEffects(run, steps, out var bound, out string siteDenial))
            { RejectChatTool(command, siteDenial, code: "site_constraint"); return; }
            steps = bound;
            if (!ValidateTaskSteps(steps, 0, out var invalid))
            { RejectChatTool(command, invalid); return; }
            var goal = siteGoal ?? run.Goal;
            bool omittedFishing = run.ResumeGoal == null && run.Goal?.Stages == null &&
                (run.Semantics?.FishingEffect == true || run.Authority.MayCommissionFishing) &&
                !steps.Any(step => step.Operation == "fish_at" || step.Operation == "investigate_site" && StepText(step.Arguments, "finish") == "fish");
            // A sealed fishing request with an explicit search boundary cannot
            // be replaced by travel. Preserve its range feedback before the
            // general effect gate rejects that unsanctioned movement.
            if (omittedFishing && run.Authority.LocalSearchRadius.HasValue &&
                run.Semantics?.Effects.Any(grant => grant.Effect == "fish_at") == true)
            { RejectChatTool(command, ChatAuthority.ScopedSearchRequired, code: "site_constraint"); return; }
            if (run.ResumeGoal == null && run.Authority.RequestsCoastalQuestFishing && run.Authority.QuestFishingQuantity != 1 &&
                steps.Any(step => step.Operation == "fish_at"))
            { RejectChatTool(command, CoastalQuestQuantityLimit); return; }
            if (omittedFishing)
            {
                RejectChatTool(command, run.Authority.LocalSearchRadius.HasValue ? ChatAuthority.ScopedSearchRequired :
                    "计划没有保留本次委托的钓鱼要求。");
                return;
            }
            string key = PlanFingerprint(steps);
            if (run.SubmittedPlans.Count != 0)
            {
                if (!run.SubmittedPlans.TryGetValue(key, out var priorAdmission))
                {
                    if (ReportLegacySiteFishingAdmission(command, steps)) return;
                    // Preserve a specific exhausted item or currency grant
                    // on legacy input. The receipt still belongs to the first
                    // plan, and a differently shaped call cannot resubmit it.
                    string reason = "本条委托已经受理，当前请求与已登记计划不同。";
                    if (run.ResumeGoal == null && run.Goal?.Action == null && run.Goal?.Stages == null &&
                        !run.Authority.Plan(steps, out var consumed) && consumed.Denial != ChatAuthority.Denied)
                        reason = consumed.Denial;
                    RejectChatTool(command, reason);
                    return;
                }
                var existing = GetTask(chat.Owner, chat.Profile, priorAdmission);
                CompleteChatTaskQuery(command, existing, show: false, readback: true);
                return;
            }
            if (run.ResumeGoal != null)
            {
                SubmitReplannedGoal(command, identity, steps);
                return;
            }
            if (RejectRepeatedChatWrite(command)) return;

            if (run.Semantics?.Act == "revise" && goal == null)
            { RejectChatTool(command, "请用当前目标编号和相应的修订入口保留原任务。"); return; }
            if (goal == null && !PlayerAllowsPlan(run, steps, out goal, out var effectDenial, out var effectCode))
            {
                RejectChatTool(command, effectDenial ?? (SiteStandbySubmissionHint(run) ??
                    ChatAuthority.Denied + "任务须保留原话中全部请求的效果及对象。"), code: effectCode ?? "player_effect");
                return;
            }
            ChatAuthority.Cost cost = null;
            var anchor = siteAnchor ?? run.Anchor;
            int stageCount = 0;
            IReadOnlyList<int?> outputSlots = null;
            if (goal?.Stages != null)
            {
                stageCount = MatchGoalStages(goal, steps, out outputSlots);
                if (stageCount == 0)
                { RejectChatTool(command, "计划必须从第一个未完成的要求开始，并保留已登记的操作、对象与顺序。"); return; }
                if (!AuthorizeChatPlan(run, steps, out cost, out anchor, declared: true, staged: true,
                    accounting: ProjectPlanAccounting(goal, outputSlots)))
                { RejectChatTool(command, cost.Denial ?? ChatAuthority.Denied); return; }
            }
            else if (goal != null)
            {
                if (!AllowedSitePlan(run, goal, steps, siteGoal != null) ||
                    run.Intent != GoalIntent.Revise && !AllowsSiteGoalEffects(run, goal))
                { RejectChatTool(command, "计划与已登记的地点、动作、数量或收尾安排不一致。"); return; }
                anchor = siteAnchor ?? goal.Anchor;
            }
            else
            {
                // A registered strategy has already reselected its live
                // recipe and source. Keep the native preparation permission
                // for its inputs while the independent grant binds effects.
                if (!AuthorizeChatPlan(run, steps, out cost, out anchor, declared: command.Call.Name != "submit_strategy"))
                { RejectChatTool(command, cost.Denial ?? ChatAuthority.Denied); return; }
                if (!run.Authority.CompletesCraftRequirements(steps, cost))
                { RejectChatTool(command, "计划没有保留要求制作的完整数量。"); return; }
                if (!CompleteRequestedFinish(run.Authority, steps))
                { RejectChatTool(command, "计划没有保留本条委托要求的收尾动作。"); return; }
                goal = new ChatGoal
                {
                    Boundary = run.Boundary, Anchor = anchor, Subject = title, RawEvidence = run.PlayerText,
                    MessageId = run.Id, Permission = run.Authority, PlayerPermission = run.Semantics,
                    AccountingEffects = BindPlanAccounting(run, steps),
                    ForbidWormhole = run.Authority.ForbidsWormhole
                };
            }
            goal.ForbidWormhole |= run.Semantics?.WormholePermission == "forbid";
            if (goal.ForbidWormhole && steps.Any(WormholeStep))
            { RejectChatTool(command, "当前委托禁止使用虫洞药水。"); return; }
            if (outputSlots == null && (steps.Any(UsesStepReference) || goal.AccountingEffects != null))
                outputSlots = Enumerable.Range(0, steps.Count).Select(index => (int?)index).ToArray();
            if (!ReferencesEarlierGoalSteps(steps, 0, outputSlots))
            { RejectChatTool(command, "步骤只能引用同一目标中位于它之前的实际回执。"); return; }

            var prior = chat.Goal;
            if (prior != null && SameGoalWorld(prior.Boundary, run.Boundary) &&
                taskLedger.TryGetValue(prior.TaskId, out var previousJob))
            {
                if (OverlapsUnsettledResource(previousJob, steps))
                { RejectChatTool(command, "上一项资源操作尚未核对结果，等待原版回执后才能提交新操作。"); return; }
                if (goal.RevisionTaskId == Guid.Empty && SameFishingOrigin(previousJob, steps, anchor) &&
                    (previousJob.Active && prior.RawEvidence == run.PlayerText && PlanFingerprint(previousJob.Steps) == key ||
                    actors.TryGetValue(run.Boundary.Profile, out var activeActor) &&
                    ContinuousFishingMatches(activeActor, prior, goal, previousJob, steps)))
                {
                    var view = CurrentGoalTask(chat, previousJob.View);
                    run.Goal = prior;
                    if (chat.PendingGoal == goal) chat.PendingGoal = null;
                    run.SubmittedPlans[key] = prior.TaskId;
                    MarkChatEffectAccepted(run);
                    CompleteChatTaskQuery(command, view, show: false);
                    return;
                }
            }

            var fixedSites = FixedGoalSiteReferences(goal, steps);
            if (fixedSites != null && (!actors.TryGetValue(run.Boundary.Profile, out var siteActor) ||
                fixedSites.Any(site => !HasCurrentFixedSite(siteActor, site))))
            {
                RejectChatTool(command, "已指定的现场已变化或无法核实，请重新核实原地点。", code: "site_witness");
                return;
            }
            goal.Requirements = steps.ToArray();
            if (run.Semantics?.Travel is CompanionTravelMethod requestedMethod &&
                (run.Semantics.Act == "commission" || goal.RevisionTaskId != Guid.Empty && prior?.Id == goal.Id))
            {
                if (!ResolveNamedGoalPylon(run, run.Semantics.SourcePylonName, null, out var from) ||
                    !ResolveNamedGoalPylon(run, run.Semantics.DestinationPylonName, null, out var to) || from.HasValue && from == to)
                { RejectChatTool(command, "先用 observe_travel 核实指定的晶塔，再按同一委托提交。", code: "travel_reference"); return; }
                goal.TravelMethod = requestedMethod;
                goal.SourcePylon = run.Semantics.ClearSourcePylon ? null : from ?? goal.SourcePylon;
                goal.DestinationPylon = run.Semantics.ClearDestinationPylon ? null : to ?? goal.DestinationPylon;
                if (goal.SourcePylon.HasValue && goal.SourcePylon == goal.DestinationPylon)
                { RejectChatTool(command, "出发与抵达不能使用同一座晶塔。请核实这次指定的晶塔。"); return; }
            }
            bool replacesSameGoal = prior?.Id == goal.Id && goal.RevisionTaskId == prior.TaskId && prior.TaskId != Guid.Empty;
            CompanionTaskSnapshot result;
            if (replacesSameGoal) prior.ReplacingTask = prior.TaskId;
            try
            {
                result = SubmitGoalTask(identity, title.Trim(), steps, anchor, Guid.NewGuid(), goal.Id, goal.ForbidWormhole, exactItem,
                    chatProcess: run.ProcessId, chatHistoryEpoch: run.HistoryEpoch,
                    requireWorldSpawn: goal.Permission.SpawnDestination == "world",
                    // An explicit nearest comparison also binds a plain
                    // native plan whose generic goal has no selection field.
                    preferObservedShore: !goal.Nearest && !run.Authority.RequestsNearestSurvey &&
                        (goal.Action == "fish" && goal.RelativeTo == "companion" ||
                         steps.Count == 1 && steps[0].Operation == "investigate_site" && RunsSiteFishing(steps[0]) &&
                         StepText(steps[0].Arguments, "relative_to") == "here"),
                    travelMethod: goal.TravelMethod, sourcePylon: goal.SourcePylon, destinationPylon: goal.DestinationPylon,
                    goalOutputMap: outputSlots,
                    hasLaterCombat: goal.Stages?.Skip(goal.NextStage + stageCount)
                        .Any(stage => stage.Options.Any(option => option.Any(TakesTaskCombat))) == true);
            }
            finally { if (replacesSameGoal) prior.ReplacingTask = Guid.Empty; }
            if (result.TaskId != Guid.Empty)
            {
                if (cost != null) run.Authority.Commit(cost);
                if (cost != null) goal.CurrentCost = cost;
                taskLedger[result.TaskId].FixedSiteReferences = fixedSites;
                taskLedger[result.TaskId].AccountingEffects = NativeAccountingOrdinals(goal, ProjectPlanAccounting(goal, outputSlots));
                if (replacesSameGoal)
                {
                    if (taskLedger.TryGetValue(prior.TaskId, out var source)) CarryGoalFishingProgress(source, result.TaskId);
                    goal.PreviousTasks.Add(prior.TaskId);
                    if (prior.TravelMethod == goal.TravelMethod && prior.SourcePylon == goal.SourcePylon &&
                        prior.DestinationPylon == goal.DestinationPylon && actors.TryGetValue(run.Boundary.Profile, out var sameBody))
                        sameBody.Behavior.Navigator.CarryPylonReceipt(prior.TaskId, result.TaskId);
                }
                goal.TaskId = result.TaskId;
                goal.AdmittedStages = stageCount;
                goal.SiteCursor = SharedWorldMemory?.SitePageVersion ?? 0;
                goal.Progress = FormatTaskPublic(result);
                run.Goal = chat.Goal = goal;
                chat.PendingGoal = null;
                chat.ControlEpoch++;
                run.SubmittedPlans.Add(key, result.TaskId);
                MarkChatEffectAccepted(run);
            }
            else if (run.OnsiteRequested) run.OnsiteRejection = FormatTaskPublic(result);
            if (goal.HistoryTextRetired)
                CompleteChatTaskQuery(command, result, error: result.TaskId == Guid.Empty, show: false);
            else
            {
                string receipt = FormatTask(result);
                CompleteChatQuery(command, receipt, FormatTaskPublic(result), error: result.TaskId == Guid.Empty, show: false, privateFact: receipt);
            }
        }

        private static HashSet<string> FixedGoalSiteReferences(ChatGoal goal, IReadOnlyList<CompanionTaskStep> steps)
        {
            HashSet<string> references = null;
            foreach (var step in steps)
            {
                if (step.Operation != "investigate_site") continue;
                string site = StepText(step.Arguments, "site");
                bool orderedStay = goal.Action == null && StepText(step.Arguments, "finish") == "stay";
                if (site == null || !orderedStay && site != goal.ChosenSite && goal.PlayerPermission?.Effects.Any(effect =>
                    StepText(effect.Scope, "reference") == site) != true) continue;
                // The admitted native step keeps the original witnessed
                // token. Ordinary queried suggestions do not fix a pool.
                if (references == null) references = new HashSet<string>(StringComparer.Ordinal);
                references.Add(site);
            }
            return references;
        }

        private bool HasCurrentFixedSite(Actor actor, string reference) =>
            TryResolveSite(reference, actor, out var witness) && ActualSiteResource(witness.Candidate.Point, witness.Spec, false);

        private static bool OwnsContinuousFishing(Actor actor, Guid taskId) =>
            taskId != Guid.Empty && actor.TaskControlId == taskId &&
            (actor.Fishing?.OwnerTaskId == taskId || actor.ContinuousSiteFishing?.Job.Id == taskId);

        private static bool SameFishingOrigin(TaskJob job, IReadOnlyList<CompanionTaskStep> steps, FishingAnchor anchor)
        {
            // Identical tool arguments can carry different frozen here
            // locations. Do not turn a previous pool receipt into an admission
            // at the new player anchor just because the plan text is identical.
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (!RunsSiteFishing(step) || StepText(step.Arguments, "destination") != "here" &&
                    StepText(step.Arguments, "relative_to") != "here") continue;
                if (i >= job.StepAnchors.Count || !job.StepAnchors[i].Valid || !anchor.Valid ||
                    job.StepAnchors[i].Feet.ToTileCoordinates() != anchor.Feet.ToTileCoordinates() ||
                    job.StepAnchors[i].Gravity != anchor.Gravity || job.StepAnchors[i].Seat != anchor.Seat) return false;
            }
            return true;
        }

        private static bool ContinuousFishingMatches(Actor actor, ChatGoal current, ChatGoal proposed, TaskJob job,
            IReadOnlyList<CompanionTaskStep> steps)
        {
            // A verified wet bobber settles the proof step. Its native activity
            // keeps the same task identity after the finite proof job has left.
            if (!(job.Active || OwnsContinuousFishing(actor, job.Id)) || job.Steps.Count != 1 || steps.Count != 1 ||
                !RunsSiteFishing(job.Steps[0]) || !RunsSiteFishing(steps[0]) || current.Quantity != 0 ||
                proposed.Quantity != 0 || current.Finish != proposed.Finish || proposed.RevisionTaskId != Guid.Empty)
                return false;
            if (current.Action == null || proposed.Action == null)
                return PlanFingerprint(job.Steps) == PlanFingerprint(steps);
            return current.Action == "fish" && proposed.Action == "fish" && current.Biome == proposed.Biome &&
                current.Liquid == proposed.Liquid && current.FishType == proposed.FishType &&
                current.FishingFinishCondition == proposed.FishingFinishCondition && current.Radius == proposed.Radius &&
                (current.Radius == 0 || current.RelativeTo == "here") &&
                current.RelativeTo == proposed.RelativeTo && current.Reference == proposed.Reference &&
                current.Coast == proposed.Coast && current.ChosenSite == proposed.ChosenSite && (!proposed.Nearest || current.Nearest) &&
                (!proposed.ForbidWormhole || current.ForbidWormhole) &&
                (current.Biome != null || current.Liquid != null || current.Coast != null || current.Subject == proposed.Subject);
        }

        private bool ReportLegacySiteFishingAdmission(ChatCommand command, IReadOnlyList<CompanionTaskStep> proposed)
        {
            var run = command.Run;
            var goal = run.Goal;
            if (command.Call.Name != "execute_operation" || goal?.Action != "fish" ||
                !run.SubmittedPlans.Values.Contains(goal.TaskId) || !taskLedger.TryGetValue(goal.TaskId, out var admitted) ||
                proposed.Count != 1 || proposed[0].Operation != "fish_at" || admitted.Steps[0].Operation != "fish_at" ||
                Shape(proposed[0]) != Shape(admitted.Steps[0])) return false;

            // The old single-operation caller can read the existing admission.
            // Its different quantity confers no permission to change or run the task again.
            string receipt = FormatTask(admitted.View);
            command.Reply.TrySetResult(new LlmToolResult(command.Call.Id,
                "沿用本轮已受理任务的回执。不同数量没有按新计划执行。\n" + receipt,
                recoveryFact: ShortChatFact(receipt), repeated: true));
            return true;

            string Shape(CompanionTaskStep step) => PlanFingerprint(new[] { new CompanionTaskStep(step.Operation,
                step.Arguments.Where(pair => pair.Key != "quantity").ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
                step.Repeat, step.Condition, step.Each) });
        }

        private static CompanionTaskStep ReturnToOwnerStep() =>
            new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "owner" });

        private static bool ReturnsToOwnerStep(CompanionTaskStep step) =>
            step.Operation == "move_to" && StepText(step.Arguments, "destination") == "owner";

        private static bool CompleteRequestedFinish(ChatAuthority authority, IReadOnlyList<CompanionTaskStep> steps)
        {
            if (!authority.RequestsQuestReturn) return true;
            if (authority.RequestsReturn && steps.Count == 1) return ReturnsToOwnerStep(steps[0]);
            if (authority.WaitAfterReturn) return steps.Count > 2 &&
                steps.Last().Operation == "stand_by" && ReturnsToOwnerStep(steps[steps.Count - 2]);
            return steps.Count > 1 && (ReturnsToOwnerStep(steps.Last()) ||
                steps.Last().Operation == "follow_owner" && ReturnsToOwnerStep(steps[steps.Count - 2]));
        }
        private const string CoastalQuestQuantityLimit = "原版每日渔夫任务只需要一条任务鱼。这次没有接单。";
        private const string SiteStandbyRegistrationRequired = "请先登记实际要去等候的现场地点，再提交保留该地点和等候安排的步骤。";

        private bool AuthorizeChatPlan(ChatRun run,IReadOnlyList<CompanionTaskStep> steps,out ChatAuthority.Cost cost,out FishingAnchor anchor,
            bool declared = false, bool staged = false, bool remainingEffect = false, PlayerEffect[][] accounting = null)
        {
            anchor=run.ResumeGoal?.Anchor ?? run.Anchor;
            if (run.Authority.RefersSurveyedOre && run.Authority.WorldSite == null && run.SurveyTaskAtSend == Guid.Empty &&
                steps.Any(step => step.Operation == "mine_area"))
            { cost = new ChatAuthority.Cost { Denial = SurveyOreUnavailable }; return false; }
            accounting = accounting ?? (!staged ? BindPlanAccounting(run, steps) : null);
            if (!run.Authority.Plan(steps,out cost,declared,staged,remainingEffect,run.ResumeGoal?.PlayerPermission ?? run.Semantics, accounting) ||
                !AuthorizeTradeTargets(steps, accounting, cost) ||
                !AuthorizeKnownTaskPayments(run, steps, accounting, cost) ||
                !AuthorizeChatWorldSite(run,steps,cost,ref anchor) ||
                !AuthorizeFishingPlan(run, steps, anchor, cost)) return false;
            foreach (var step in steps.Where(step=>step.Operation=="shimmer_item"))
            {
                if (step.Each.Count!=0) return false;
                if (run.Authority.ReferencesLastShimmer)
                {
                    string target=StepText(step.Arguments,"target");
                    if (anchor.WorkPoint.HasValue || !run.Authority.PriorShimmerPoint.HasValue || target!=run.Authority.PriorShimmer ||
                        !TryTaskMemoryDestination(target,out var point,out _,out _) || point!=run.Authority.PriorShimmerPoint.Value)
                    { cost.Denial="操作地点与发话时上次记录的微光池不一致。"; return false; }
                    anchor=new FishingAnchor(anchor,target,point);
                }
                if (!run.Authority.ReferencesHeld) continue;
                if (!actors.TryGetValue(run.Boundary.Profile,out var actor) || !TryTaskTalkItem(actor,run.Anchor,out _,out var held) ||
                    (!taskTalkItems[run.Anchor.TalkItemWitness].OwnerMatched && !run.Authority.NamesActorHand) ||
                    !step.Arguments.TryGetValue("item_type",out var type) || !(type is int id) || held.type!=id)
                {
                    cost.Denial="无法确认‘这件物品’是队友手里的哪一件。请写明物品名称，或让队友持有它再发送。";
                    return false;
                }
            }
            return true;
        }

        private static bool ReadTaskGuid(IReadOnlyDictionary<string, object> args, out Guid? taskId)
        {
            taskId = null;
            if (!ChatString(args, "task_id", 36, out var value)) return false;
            if (value == null) return true;
            if (!Guid.TryParseExact(value, "N", out Guid id) && !Guid.TryParseExact(value, "D", out id)) return false;
            taskId = id;
            return true;
        }

        private static bool ReadChatInt(IReadOnlyDictionary<string, object> args, string field, int defaultValue,
            int min, int max, out int value)
        {
            value = defaultValue;
            if (!args.TryGetValue(field, out var raw)) return true;
            if (!(raw is int parsed) || parsed < min || parsed > max) return false;
            value = parsed;
            return true;
        }

        private static bool ReadTaskArguments(IReadOnlyDictionary<string, object> fields,
            out IReadOnlyDictionary<string, object> arguments)
        {
            arguments = NoOperationArguments;
            if (!fields.TryGetValue("arguments", out var raw)) return true;
            arguments = raw as IReadOnlyDictionary<string, object>;
            return arguments != null;
        }

        private static bool ReadTaskSteps(IReadOnlyDictionary<string, object> args, out IReadOnlyList<CompanionTaskStep> steps)
        {
            steps = null;
            if (!args.TryGetValue("steps", out var raw) || !(raw is IReadOnlyList<object> values) || values.Count == 0 || values.Count > MaxTaskSteps) return false;
            var result = new CompanionTaskStep[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                if (!(values[i] is IReadOnlyDictionary<string, object> step) || !ChatFields(step, "operation", "arguments", "repeat", "condition", "each") ||
                    !ChatString(step, "operation", 64, out var operation) || String.IsNullOrWhiteSpace(operation) ||
                    !ReadTaskArguments(step, out var parameters) || !ReadChatInt(step, "repeat", 1, 1, 64, out int repeat)) return false;
                CompanionTaskCondition condition = null;
                if (step.TryGetValue("condition", out var test))
                {
                    if (!(test is IReadOnlyDictionary<string, object> predicate) || !ChatFields(predicate, "observation", "arguments", "expected", "wait", "timeout_ticks") ||
                        !ChatString(predicate, "observation", 64, out var observation) || String.IsNullOrWhiteSpace(observation) ||
                        !ReadTaskArguments(predicate, out var observed) || !ChatBool(predicate, "expected", out bool? expected) ||
                        !ChatBool(predicate, "wait", out bool? wait) || !ReadChatInt(predicate, "timeout_ticks", 0, 0, 216000, out int timeout))
                        return false;
                    condition = new CompanionTaskCondition(observation, observed, expected ?? true, wait ?? false, timeout);
                }
                IReadOnlyList<IReadOnlyDictionary<string, object>> each = null;
                if (step.TryGetValue("each", out var list))
                {
                    if (!(list is IReadOnlyList<object> members) || members.Count == 0 || members.Count > 64 ||
                        members.Any(member => !(member is IReadOnlyDictionary<string, object>))) return false;
                    each = members.Cast<IReadOnlyDictionary<string, object>>().ToArray();
                }
                result[i] = new CompanionTaskStep(operation, parameters, repeat, condition, each);
            }
            steps = result;
            return true;
        }

        private static string PlanFingerprint(IReadOnlyList<CompanionTaskStep> steps)
        {
            var key = new StringBuilder();
            foreach (var step in steps)
            {
                KeyPart(key, step.Operation);
                KeyPart(key, step.Arguments);
                KeyPart(key, step.Repeat);
                KeyPart(key, step.Each?.ToArray());
                if (step.Condition == null) { KeyPart(key, null); continue; }
                KeyPart(key, step.Condition.Observation);
                KeyPart(key, step.Condition.Arguments);
                KeyPart(key, step.Condition.Expected);
                KeyPart(key, step.Condition.Wait);
                KeyPart(key, step.Condition.TimeoutTicks);
            }
            return key.ToString();
        }

        private static void KeyPart(StringBuilder key, object value)
        {
            switch (value)
            {
                case IReadOnlyDictionary<string, object> map:
                    key.Append('{');
                    foreach (var field in map.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    { KeyPart(key, field.Key); KeyPart(key, field.Value); }
                    key.Append('}');
                    break;
                case IReadOnlyList<object> list:
                    key.Append('[');
                    foreach (var part in list) KeyPart(key, part);
                    key.Append(']');
                    break;
                case string text:
                    key.Append('s').Append(text.Length).Append(':').Append(text);
                    break;
                case null: key.Append('n'); break;
                default: key.Append('v').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(';'); break;
            }
        }

        private static string FormatTask(CompanionTaskSnapshot task)
        {
            if (task == null) return "没有符合查询范围的当前或最近任务。";
            return "任务 " + task.TaskId.ToString("N") + " · " + task.Title + " · " + task.State + " · 版本 " + task.Revision +
                " · 步骤 " + task.StepIndex + "/" + task.StepCount + " · " + task.Detail +
                String.Concat(task.Attempts.Skip(Math.Max(0, task.Attempts.Count - 6))
                    .Select(attempt => "\n" + attempt.Operation + " " + attempt.State + " · 操作 " + attempt.AttemptId.ToString("N") +
                        " · 完成 " + attempt.Completed + " · " + attempt.Detail +
                        (attempt.Reason == null ? "" : " · 原因 " + attempt.Reason) +
                        (String.IsNullOrEmpty(attempt.Value) ? "" : " · 结果引用 " + attempt.Value)));
        }

        private bool TaskHistoryTextCurrent(ChatSession chat, CompanionTaskSnapshot task) =>
            task == null || !taskLedger.TryGetValue(task.TaskId, out var job) ||
            !job.ChatProcess.HasValue || job.ChatHistoryEpoch == chat.HistoryEpoch && !job.ChatHistoryTextRetired;

        private bool ModelTaskTextCurrent(ChatRun run, CompanionTaskSnapshot task) =>
            TaskHistoryTextCurrent(run.Conversation, task) && ModelTaskOriginCurrent(run, task);

        private bool ModelTaskOriginCurrent(ChatRun run, CompanionTaskSnapshot task)
        {
            var chat = run.Conversation;
            if (task == null || !taskLedger.TryGetValue(task.TaskId, out var job) || !job.ChatProcess.HasValue) return true;
            var goal = chat.Goal;
            if (goal != null && task.GoalId == goal.Id) return SameModelGoal(goal.Boundary, run.Boundary);
            string origin = ProcessReplayConnection(chat, job.ChatProcess);
            return origin == null ? !chat.RequireReplayOrigin : origin == run.Boundary.Connection;
        }

        private static string FormatRetainedTaskStatus(CompanionTaskSnapshot task) =>
            "任务 " + task.TaskId.ToString("N") + " · " + task.State + " · 步骤 " + task.StepIndex + "/" + task.StepCount +
            String.Concat(task.Attempts.Skip(Math.Max(0, task.Attempts.Count - 6))
                .Select(attempt => "\n" + attempt.Operation + " " + attempt.State + " · 完成 " + attempt.Completed));

        private string FormatTaskForChat(ChatSession chat, CompanionTaskSnapshot task) =>
            TaskHistoryTextCurrent(chat, task) ? FormatTask(task) : FormatRetainedTaskStatus(task);

        private void CompleteChatTaskQuery(ChatCommand command, CompanionTaskSnapshot task, bool error = false,
            bool show = true, bool readback = false)
        {
            bool sameOrigin = ModelTaskOriginCurrent(command.Run, task);
            bool includeText = sameOrigin && TaskHistoryTextCurrent(command.Run.Conversation, task);
            string summary = FormatTaskPublic(task, includeText);
            CompleteChatQuery(command, includeText ? FormatTask(task) : sameOrigin ? FormatRetainedTaskStatus(task) : summary,
                summary, error: error, show: show, readback: readback);
        }

        private void ReadChatTaskStatus(ChatCommand command, CompanionTaskSnapshot task)
        {
            bool sameOrigin = ModelTaskOriginCurrent(command.Run, task);
            bool includeText = sameOrigin && TaskHistoryTextCurrent(command.Run.Conversation, task);
            string summary = FormatTaskPublic(task, includeText);
            string status = includeText ? FormatTask(task) : sameOrigin ? FormatRetainedTaskStatus(task) : summary;
            CompleteChatQuery(command, status, summary, show: false, privateFact: status,
                evidence: ObservationEvidence("native-task-status", status));
        }

        private static string FormatTaskPublic(CompanionTaskSnapshot task, bool includeText = true)
        {
            if (task == null) return "目前没有可查看的队友任务。";
            string state;
            switch (task.State)
            {
                case "accepted": state = "已接单"; break;
                case "running": state = "正在进行"; break;
                case "waiting": state = "正在等待"; break;
                case "blocked": state = "等待下一步"; break;
                case "paused": state = "已暂停"; break;
                case "succeeded": state = "已完成"; break;
                case "cancelled": state = "已停止"; break;
                case "skipped": state = "条件未满足"; break;
                case "unconfirmed": state = "结果未确认"; break;
                case "partial": state = "完成了一部分"; break;
                case "rejected": state = "未受理"; break;
                default: state = "未完成"; break;
            }
            return includeText ? PlayerChatFact(task.Title) + " · " + state + "。" + PlayerChatFact(task.Detail) :
                "队友任务 · " + state + "。步骤 " + task.StepIndex + "/" + task.StepCount + "。";
        }

        partial void PublishChatTaskFact(Guid ownerId, Guid profileId, string fact)
        {
            if (chats.TryGetValue((ownerId, profileId), out var chat))
                AddChatEntry(chat, "action", PlayerChatFact(fact), recover: true);
        }

        private void PublishTaskChatState(TaskJob job, string lateReceipt = null, Guid? attempt = null)
        {
            if (!chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) ||
                job.ChatProcess.HasValue && chat.HistoryEpoch != job.ChatHistoryEpoch) return;
            if (lateReceipt != null)
            {
                AddChatEntry(chat, "action", TaskHistoryTextCurrent(chat, job.View) ? PlayerChatFact(lateReceipt) :
                    FormatTaskPublic(job.View, includeText: false), attempt, recover: true,
                    presentation: LlmHistoryPresentation.Result, processId: job.ChatProcess);
                return;
            }
            PublishGoalChatState(chat, chat.Goal, CurrentGoalTask(chat, job.View));
        }

        private void PublishTaskChatProgress(TaskJob job, string detail)
        {
            if (!job.ChatProcess.HasValue)
            {
                PublishChatTaskFact(job.Identity.OwnerId, job.Identity.ProfileId, job.Title + " · " + detail);
                return;
            }
            if (chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) &&
                chat.HistoryEpoch == job.ChatHistoryEpoch)
                AddChatEntry(chat, "action", TaskHistoryTextCurrent(chat, job.View) ? PlayerChatFact(job.Title + " · " + detail) :
                    FormatTaskPublic(job.View, includeText: false), recover: true,
                    presentation: LlmHistoryPresentation.Process, processId: job.ChatProcess);
        }

        private void PublishGoalChatState(ChatSession chat, ChatGoal goal, CompanionTaskSnapshot view)
        {
            if (view == null || !taskLedger.TryGetValue(view.TaskId, out var job) ||
                !job.ChatProcess.HasValue || chat.HistoryEpoch != job.ChatHistoryEpoch) return;
            bool sameGoal = goal?.TaskId == job.Id;
            var state = (view.Revision, sameGoal ? goal.Version : 0, sameGoal ? goal.NextStage : 0, view.State, view.Detail);
            if (job.PublishedChatState is var prior && prior.HasValue && prior.Value == state) return;
            job.PublishedChatState = state;
            AddChatEntry(chat, "action", FormatTaskPublic(view, TaskHistoryTextCurrent(chat, view)), recover: true,
                presentation: view.State == "accepted" ? LlmHistoryPresentation.Process : LlmHistoryPresentation.Result,
                processId: job.ChatProcess);
        }
    }
}
