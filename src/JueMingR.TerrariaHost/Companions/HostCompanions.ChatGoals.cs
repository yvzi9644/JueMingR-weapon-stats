using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using JueMingR.TerrariaHost.ItemBrowser;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private enum GoalIntent { Chat, Status, Locate, Commission, Investigate, Revise, Return, Plan }

        private sealed class ChatSiteProposal
        {
            internal ChatGoal Goal;
            internal SiteSpec? Scope;
            internal SiteCandidate[] Options;
            internal SiteCandidate FirstChoice, SecondChoice;
            internal string ChoiceAction, ChoiceFinish, ChoiceSource;
            internal Guid ChoiceMessageId;
            internal PlayerSemantics ChoicePermission;
            internal int ChoiceQuantity;
            internal bool DepartureDeclined, ChoiceForbidWormhole;
        }

        // Game-thread goal state outlives the model call and its wire history.
        private sealed class ChatGoal
        {
            internal ChatBoundary Boundary;
            internal Guid Id = Guid.NewGuid();
            internal Guid MessageId;
            internal Guid ReplacingTask;
            internal int Version = 1;
            internal FishingAnchor Anchor;
            internal string Subject, RawEvidence, Action, Finish, Biome, Liquid, RelativeTo, Reference, SearchPurpose, Coast, ChosenSite;
            internal int Radius, Quantity, FishType;
            internal string FishingFinishCondition;
            internal bool EndFishingWhenBlocked => FishingFinishCondition != null;
            internal int Ore = -1;
            internal string PriorPlace;
            internal Point? PriorPoint;
            internal Guid TaskId;
            internal Guid RevisionTaskId;
            internal bool Cancelled, FromProposal, Nearest, ForbidWormhole, QuestFish;
            // The admitted plan may keep its private original permission, but
            // its cleared wording cannot become the next transcript's facts.
            internal bool HistoryTextRetired;
            internal CompanionTravelMethod TravelMethod;
            internal Point? SourcePylon, DestinationPylon;
            internal int PylonCandidateCount;
            internal IReadOnlyList<CompanionTaskStep> Requirements;
            internal readonly HashSet<string> PlanningEvents = new HashSet<string>(StringComparer.Ordinal);
            internal long WorldRevision;
            internal long SiteCursor;
            internal uint NextResourceEvidenceCheck;
            internal Guid ResourceEvidenceTask;
            internal int ResourceEvidenceStep, ResourceEvidence = -1;
            internal bool PlanPending;
            internal string RetryPlanningEvent;
            internal uint RetryPlanningAt;
            internal string PlanningProblem;
            internal string PlanningConnectionProblem;
            internal bool PlanningPaused;
            internal bool AwaitingBody;
            internal int BodyVersion;
            internal int DiagnosticPlanningCount;
            internal IReadOnlyList<GoalRequirement> Stages;
            internal ChatAuthority Permission;
            internal PlayerSemantics PlayerPermission;
            internal PlayerEffect[][] AccountingEffects;
            internal ChatAuthority.Cost CurrentCost;
            internal int NextStage, AdmittedStages;
            internal readonly List<Guid> PreviousTasks = new List<Guid>();
            internal readonly List<(Guid Message, string Text)> PlanOrigins = new List<(Guid, string)>();
            internal CompanionTaskOutcome SiteObservation;
            internal string Progress;
            internal string Purpose => SearchPurpose ?? SiteActionPurpose(Action);
            internal string End => Finish == "stay" && Action != "fish" ? Finish : Action;
        }

        private static readonly LlmToolDefinition[] GoalChatTools =
        {
            ChatTool("interpret_goal", "由你理解玩家本句。locate 只查地点；commission 接普通地点委托，action 区分前往(arrive)、在当地等待(stay)、到场调查(survey)、钓鱼(fish)。" +
                "本句重述了地点时，subject 填本句指向的对象；接续上一处时填 target=previous，并省略已沿用的地点条件。investigate 是接续调查的兼容形式，也可填 target=previous。" +
                "evidence 可照引玩家原话。区分真实委托、问询、假设和引用。各地点任务可填 selection=nearest；明确选择已知第一处或第二处时，填写 first 或 second，沿用原委托。" +
                "标明实有地点与数量。明确指定鱼种用 item_type，明确要求缺饵或背包装不下时收竿才用 finish_if_blocked；finish=stay、return、return_and_stay 表示留守、返回、返回后留守；forbid_wormhole=true 禁止使用虫洞。" +
                "通用委托用 plan，subject 摘要，requirements 按完成顺序，每个要求含 id、steps（原生能力）和可选 alternatives（保留相同效果、数量和地点的其他步骤数组）。已能决定的连续阶段一次提交给游戏，真正需要新事实的阶段依执行回执继续。revise 给出 goal_id 和本条改令涉及的未受理要求 id，各备选都须按顺序落实玩家明确更改的全部效果。同时修改当前交通与后续要求时，一起提供 travel 对象和 requirements。已明确指定晶塔时先读现场，再传真实塔引用。只读进度用 {\"intent\":\"status\"}。action_evidence 与 finish_evidence 为兼容旧调用，正常理解无需填写。地点和动作确定时，commission 可带 commit=true 直接受理。",
                "\"intent\":{\"type\":\"string\",\"enum\":[\"chat\",\"status\",\"locate\",\"commission\",\"investigate\",\"revise\",\"return\",\"plan\"]},\"subject\":{\"type\":\"string\"}," +
                "\"target\":{\"type\":\"string\",\"enum\":[\"previous\"]},\"goal_id\":{\"type\":\"string\"},\"action\":{\"type\":\"string\",\"enum\":[\"arrive\",\"stay\",\"fish\",\"observe\",\"survey\"]},\"finish\":{\"type\":\"string\",\"enum\":[\"stay\",\"return\",\"return_and_stay\"]},\"forbid_wormhole\":{\"type\":\"boolean\"}," +
                "\"commit\":{\"type\":\"boolean\"},\"evidence\":{\"type\":\"string\"},\"action_evidence\":{\"type\":\"string\"},\"finish_evidence\":{\"type\":\"string\"}," +
                "\"biome\":{\"type\":\"string\"},\"liquid\":{\"type\":\"string\",\"enum\":[\"water\",\"shimmer\",\"honey\",\"lava\"]}," +
                "\"material\":{\"type\":\"string\"},\"selection\":{\"type\":\"string\",\"enum\":[\"nearest\",\"first\",\"second\"]}," +
                "\"relative_to\":{\"type\":\"string\",\"enum\":[\"companion\",\"here\",\"selected\",\"reference\"]},\"reference\":{\"type\":\"string\"}," +
                "\"reference_evidence\":{\"type\":\"string\"},\"purpose\":{\"type\":\"string\",\"enum\":[\"fish\",\"stand\",\"observe\"]}," +
                "\"radius\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8400}," +
                "\"quantity\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":100}," +
                "\"item_type\":{\"type\":\"integer\",\"minimum\":1},\"finish_if_blocked\":{\"type\":\"boolean\"}," + GoalRequirementsField + "," + GoalRevisionTravelField, ",\"required\":[\"intent\"]," + InterpretGoalShape),
            ChatTool("find_game", "查询现场与知识。sites 可在写目标以前查，使用已封存的地点条件，或在 arguments 指定 query_sites 的 biome、liquid、purpose、relative_to、reference、radius、ore_type、limit。" +
                "liquid 指原版液体，purpose 指需要核实的用途，radius 指以参照点为中心的图格范围。地点凭据表示只读事实，写委托用 interpret_goal 的 commission 保留玩家原条件。" +
                "capabilities 给简要概览；details 按 operation 查能力参数；observe 按 operation 做登记的现场观察；tool 用 operation 指定其他只读工具，arguments 传它的参数。",
                "\"kind\":{\"type\":\"string\",\"enum\":[\"sites\",\"capabilities\",\"details\",\"observe\",\"tool\"]}," +
                OperationField + ",\"arguments\":{\"type\":\"object\"}", ",\"required\":[\"kind\"]," + FindGameShape),
            ChatTool("start_local_task", "按玩家委托提交实际动作。operation 使用 details 给出的能力 ID，arguments 直接传该能力参数。" +
                "多步委托提交有序 steps，保留数量、顺序和收尾安排。顶层 site 用于已登记的地点目标。move_to 的地点凭据使用 arguments.reference。",
                "\"site\":{\"type\":\"string\"}," + OperationField + ",\"arguments\":{\"type\":\"object\"}," +
                "\"title\":{\"type\":\"string\",\"maxLength\":100}," + StepsField, "," + StartLocalTaskShape),
            PlayerSemanticsTool,
            GoalTravelTool,
            GoalWormholeTool
        };

        private static readonly LlmToolDefinition[] SiteContinuationTools =
        {
            GoalChatTools[1],
            GoalTravelTool,
            ChatTool("start_local_task", "继续同一地点委托。可用空对象重新查找原条件，或给出同条件的 site 凭据，也可交给游戏执行剩余 steps。",
                "\"site\":{\"type\":\"string\",\"maxLength\":64},\"title\":{\"type\":\"string\",\"maxLength\":100}," + StepsField,
                ",\"oneOf\":[{\"required\":[\"steps\"],\"not\":{\"required\":[\"site\"]}}," +
                "{\"not\":{\"anyOf\":[{\"required\":[\"steps\"]},{\"required\":[\"title\"]}]}}]")
        };

        private static readonly LlmToolDefinition[] PlanContinuationTools =
        {
            GoalChatTools[1],
            GoalTravelTool,
            ChatTool("start_local_task", "继续同一委托的原版步骤。保留已登记的目标、数量、范围和顺序。",
                "\"title\":{\"type\":\"string\",\"maxLength\":100}," + StepsField, ",\"required\":[\"steps\"]")
        };

        private const string ReadOnlyGoalIntentShape = "{\"properties\":{\"intent\":{\"enum\":[\"chat\",\"status\"]}},\"maxProperties\":1}";
        private const string InterpretGoalShape = "\"oneOf\":[" + ReadOnlyGoalIntentShape +
            ",{\"properties\":{\"intent\":{\"enum\":[\"return\"]}},\"maxProperties\":1}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"locate\"]}},\"required\":[\"subject\"],\"not\":{\"anyOf\":[{\"required\":[\"commit\"]},{\"required\":[\"travel\"]}]}}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"plan\"]}},\"required\":[\"subject\",\"requirements\"],\"not\":{\"anyOf\":[{\"required\":[\"commit\"]},{\"required\":[\"travel\"]}]}}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"commission\"]},\"action\":" + CommissionActions + ",\"selection\":{\"enum\":[\"nearest\"]}}," +
                "\"required\":[\"subject\",\"action\"],\"not\":{\"anyOf\":[{\"required\":[\"target\"]},{\"required\":[\"travel\"]}]}}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"commission\"]},\"action\":" + CommissionActions + "},\"required\":[\"target\"]," +
                "\"not\":{\"anyOf\":[{\"required\":[\"relative_to\"]},{\"required\":[\"reference\"]},{\"required\":[\"reference_evidence\"]}," +
                "{\"required\":[\"radius\"]},{\"required\":[\"goal_id\"]},{\"required\":[\"requirements\"]},{\"required\":[\"travel\"]}]}," +
                "\"anyOf\":[{\"required\":[\"action\"]},{\"required\":[\"selection\"],\"properties\":{\"selection\":{\"enum\":[\"first\",\"second\"]}}}]}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"investigate\"]}},\"not\":{\"anyOf\":[{\"required\":[\"commit\"]},{\"required\":[\"travel\"]}]}}," +
            "{\"properties\":{\"intent\":{\"enum\":[\"revise\"]}},\"not\":{\"required\":[\"commit\"]}," +
                "\"if\":{\"anyOf\":[{\"required\":[\"travel\"]},{\"required\":[\"requirements\"]}]},\"then\":{\"required\":[\"goal_id\"]}}]";
        private const string CommissionActions = "{\"enum\":[\"arrive\",\"stay\",\"survey\",\"fish\"]}";
        private const string FindGameShape = "\"oneOf\":[" +
            "{\"properties\":{\"kind\":{\"enum\":[\"sites\"]},\"arguments\":" + SiteLookupShape + "},\"not\":{\"required\":[\"operation\"]}}," +
            "{\"properties\":{\"kind\":{\"enum\":[\"capabilities\"]},\"arguments\":{\"maxProperties\":0}},\"not\":{\"required\":[\"operation\"]}}," +
            "{\"properties\":{\"kind\":{\"enum\":[\"details\"]},\"arguments\":{\"maxProperties\":0}},\"required\":[\"operation\"]}," +
            "{\"properties\":{\"kind\":{\"enum\":[\"observe\",\"tool\"]}},\"required\":[\"operation\"]}]";
        private const string SiteLookupShape = "{\"additionalProperties\":false,\"properties\":{" +
            "\"biome\":{\"type\":\"string\"},\"liquid\":{\"type\":\"string\",\"enum\":[\"water\",\"shimmer\",\"honey\",\"lava\"]}," +
            "\"purpose\":{\"enum\":[\"fish\",\"stand\",\"observe\"]},\"relative_to\":{\"enum\":[\"companion\",\"here\",\"selected\",\"reference\"]}," +
            "\"reference\":{\"type\":\"string\"},\"radius\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":8400}," +
            "\"ore_type\":{\"type\":\"integer\"},\"limit\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":8}}}";
        private const string StartLocalTaskShape = "\"oneOf\":[" +
            "{\"required\":[\"operation\"],\"not\":{\"anyOf\":[{\"required\":[\"site\"]},{\"required\":[\"steps\"]},{\"required\":[\"title\"]}]}}," +
            "{\"required\":[\"steps\"],\"not\":{\"anyOf\":[{\"required\":[\"site\"]},{\"required\":[\"operation\"]},{\"required\":[\"arguments\"]}]}}," +
            "{\"not\":{\"anyOf\":[{\"required\":[\"operation\"]},{\"required\":[\"steps\"]},{\"required\":[\"arguments\"]},{\"required\":[\"title\"]}]}}]";

        private bool DispatchGoalChatTool(ChatCommand command, Actor actor)
        {
            switch (command.Call.Name)
            {
                case "interpret_goal": InterpretChatGoal(command, actor); return true;
                case "find_game": FindChatGame(command, actor); return true;
                case "start_local_task": StartChatGoal(command, actor); return true;
                case "interpret_player_request": ReadPlayerSemantics(command); return true;
                case "revise_goal_travel": ReviseGoalTravel(command, actor); return true;
                case "recall_via_owner": RecallGoalThroughOwner(command, actor); return true;
                default: return false;
            }
        }

        private void InterpretChatGoal(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var args = command.Call.Arguments;
            if (!ChatString(args, "intent", 12, out string label) || String.IsNullOrWhiteSpace(label) ||
                !Enum.TryParse(label, true, out GoalIntent intent) || !String.Equals(intent.ToString(), label, StringComparison.OrdinalIgnoreCase))
            { RejectChatTool(command, "请选择要查的位置、委托或当前进度。"); return; }
            bool structuredRevision = intent == GoalIntent.Revise && (args.ContainsKey("requirements") || args.ContainsKey("travel"));
            bool goalWrite = intent != GoalIntent.Chat && intent != GoalIntent.Status && intent != GoalIntent.Locate;
            if ((structuredRevision || goalWrite && run.AcceptedGoalRevision != null) && ReplyToRepeatedGoalRevision(command)) return;
            if (intent != GoalIntent.Revise && args.ContainsKey("travel"))
            { RejectChatTool(command, "只有 revise 可以提交交通改法。"); return; }
            if (goalWrite && run.AcceptedEffect != 0)
            {
                if (run.Goal?.TaskId != null && run.Goal.TaskId != Guid.Empty)
                    ReplyToGoal(command, ExplainChatGoal(run, run.Goal), official: true, repeated: true);
                else RejectChatTool(command, "本条消息的游戏操作已经受理，请查进度。", repeated: true);
                return;
            }
            if ((intent == GoalIntent.Commission || intent == GoalIntent.Investigate || intent == GoalIntent.Plan) &&
                run.Semantics?.Act != "commission")
            { RejectChatTool(command, ChatAuthority.Denied, code: "player_effect"); return; }
            if (intent == GoalIntent.Plan || structuredRevision)
            { InterpretGoalRequirements(command, actor, structuredRevision); return; }
            if (intent == GoalIntent.Chat || intent == GoalIntent.Status)
            {
                if (intent == GoalIntent.Chat)
                {
                    if (!ChatFields(args, "intent")) { RejectChatTool(command, "普通聊天无需登记新目标。"); return; }
                    ReplyToGoal(command, "直接回复玩家。");
                    return;
                }
                var accepted = run.Conversation.Goal;
                if (accepted != null && !SameGoalWorld(accepted.Boundary, run.Boundary)) accepted = null;
                bool hasActive = accepted?.TaskId != null && accepted.TaskId != Guid.Empty && HasLiveGoal(run.Conversation);
                const string statusRejection = "这次进度查询没有成功，已有任务继续。";
                if (!ChatFields(args, "intent"))
                {
                    RejectChatTool(command, "进度只读查询用 interpret_goal，参数只填 {\"intent\":\"status\"}。",
                        code: "status_arguments", publicReason: statusRejection);
                    return;
                }
                run.StatusReadFailure = null;
                var pending = run.Conversation.PendingGoal;
                if (pending != null && (!SameGoalWorld(pending.Boundary, run.Boundary) || pending.TaskId != Guid.Empty))
                    pending = null;
                var prior = hasActive ? accepted : pending ?? accepted;
                var task = prior == null ? GetTask(run.Boundary.Owner, run.Boundary.Profile) :
                    prior.TaskId == Guid.Empty ? null : GetTask(run.Boundary.Owner, run.Boundary.Profile, prior.TaskId);
                if (task != null) RememberStatusBasis(run, CurrentGoalTask(run.Conversation, task));
                string state = prior != null ? ExplainChatGoal(run, prior) :
                    run.Proposal?.Goal.Progress ?? FormatTaskPublic(task, ModelTaskTextCurrent(run, task));
                var attempt = LatestChatAttempt(run);
                if (hasActive && pending != null && pending.Id != attempt?.GoalId)
                    state += "\n另有一项尚待提交：" + ExplainChatGoal(run, pending);
                if (attempt != null && (prior?.Id != attempt.GoalId || !state.Contains(attempt.Reason)))
                    state += "\n最近另一次尝试尚未受理：" + attempt.Reason;
                run.StatusReadText = PlayerChatFact(state);
                ReplyToGoal(command, state, official: true);
                return;
            }
            if (intent == GoalIntent.Investigate) { InterpretSurvey(command, actor); return; }
            if (intent == GoalIntent.Return) { InterpretSurveyReturn(command, actor); return; }
            if (args.ContainsKey("target") || intent == GoalIntent.Commission && run.Proposal != null &&
                ChatString(args, "subject", 96, out string targetName) && run.Authority.IsPreviousSitePhrase(targetName))
            { InterpretPreviousSite(command, actor, intent); return; }

            if (!ChatFields(args, "intent", "subject", "action", "finish", "evidence", "action_evidence", "finish_evidence",
                    "biome", "liquid", "material", "relative_to", "reference", "reference_evidence", "purpose", "radius", "quantity", "selection", "forbid_wormhole", "commit", "item_type", "finish_if_blocked") ||
                !ChatString(args, "subject", 96, out string subject) || !ChatString(args, "action", 8, out string action) ||
                !ChatString(args, "finish", 16, out string finish) || finish != null && finish != "stay" && !FinishesWithReturn(finish) ||
                !ChatBool(args, "forbid_wormhole", out bool? forbidWormhole) ||
                !ChatBool(args, "commit", out bool? commit) || commit.HasValue && intent != GoalIntent.Commission ||
                !ChatString(args, "evidence", MaxChatText, out string evidence) ||
                !ChatString(args, "action_evidence", 80, out string cue) || !ChatString(args, "finish_evidence", 80, out string endCue) ||
                !ChatString(args, "biome", 32, out string biome) || !ChatString(args, "liquid", 12, out string liquid) ||
                !ChatString(args, "material", 64, out string material) ||
                !ChatString(args, "selection", 8, out string selection) || selection != null && selection != "nearest" ||
                !ChatString(args, "relative_to", 12, out string relative) || !ChatString(args, "reference", 96, out string reference) ||
                !ChatString(args, "reference_evidence", 80, out string referenceCue) || !ChatString(args, "purpose", 8, out string purpose) ||
                !ReadChatInt(args, "radius", 0, 0, 8400, out int radius) || !ReadChatInt(args, "quantity", 0, 0, 100, out int quantity) ||
                !ReadChatInt(args, "item_type", 0, 1, ItemID.Count - 1, out int fishType) ||
                !ChatBool(args, "finish_if_blocked", out bool? endWhenBlocked))
            { RejectChatTool(command, "地点参数缺失或不适用于这个意图。常规要填写 subject 和行动，selection 可用 nearest，现场结果由游戏核实。"); return; }

            bool revised = intent == GoalIntent.Revise;
            var previous = revised ? CurrentChatGoal(run) : null;
            Guid revisionTask = previous == null ? Guid.Empty : previous.TaskId == Guid.Empty ? previous.RevisionTaskId : previous.TaskId;
            string namedOrigin = ExplicitSiteOrigin(run.Authority.GameRequestText);
            int? requestedRadius = run.Authority.LocalSearchRadius;
            if (requestedRadius.HasValue && (requestedRadius <= 0 || requestedRadius > 8400 || radius != requestedRadius))
            {
                string reason = requestedRadius > 0 && requestedRadius <= 8400 ?
                    "本条消息把搜索范围限定在 " + requestedRadius + " 格内，请按这个距离核实地点。" :
                    "本条消息给出的搜索距离无法用于查找地点。";
                RejectChatTool(command, reason);
                return;
            }
            if (revised && (previous == null || previous.Cancelled || previous.Action == "observe" || !RevisionTaskCurrent(actor, revisionTask)))
            { RejectChatTool(command, "原委托已停止或结束，需要一条新的明确委托。"); return; }
            if (revised && (run.Semantics?.Act != "revise" || run.GoalAtSend != previous.Id ||
                run.GoalVersionAtSend != previous.Version || run.StartingControlEpoch != run.Conversation.ControlEpoch))
            { RejectChatTool(command, "本条消息没有明确要求修改当前地点委托。原有任务继续。"); return; }
            bool changedOrigin = revised && relative != null && (relative != previous.RelativeTo ||
                reference != null && reference != previous.Reference || relative == "here" && relative == namedOrigin);
            var change = run.Semantics?.Effects.FirstOrDefault(grant => grant.Effect == SiteSemanticEffect(previous?.Action));
            bool permitsOrigin = relative != null && (relative == namedOrigin || relative == "reference" && reference != null) &&
                relative == StepText(change?.Scope ?? NoOperationArguments, "relative_to") &&
                (reference == null || reference == StepText(change.Scope, "reference"));
            bool permitsRadius = requestedRadius.HasValue && change?.Scope.TryGetValue("radius", out var sealedRadius) == true &&
                Equals(radius, sealedRadius);
            bool changedFinish = revised && finish != null && finish != previous.Finish;
            bool permitsFinish = finish == "stay" && run.Semantics?.Allows("stand_by", NoOperationArguments) == true ||
                FinishesWithReturn(finish) && run.Semantics?.Allows("move_to", ReturnToOwnerStep().Arguments) == true &&
                (finish != "return_and_stay" || run.Semantics.Allows("stand_by", NoOperationArguments));
            if (revised && (subject != null && subject != previous.Subject || biome != null && NormalizeSiteBiome(biome) != previous.Biome ||
                liquid != null && liquid != previous.Liquid || action != null && action != previous.Action ||
                previous.TaskId != Guid.Empty && previous.Quantity > 0 || args.ContainsKey("quantity") && quantity != previous.Quantity ||
                args.ContainsKey("radius") && radius != previous.Radius && !permitsRadius ||
                changedOrigin && !permitsOrigin || changedFinish && !permitsFinish || forbidWormhole == true && !previous.ForbidWormhole &&
                run.Semantics.WormholePermission != "forbid" && !run.Authority.ForbidsWormhole ||
                !(changedOrigin || requestedRadius.HasValue && radius != previous.Radius || changedFinish)))
            { RejectChatTool(command, "这条修订需要指向当前委托，并写清要调整的距离、参照点或到达后的安排。"); return; }

            subject = previous?.Subject ?? subject;
            if (intent == GoalIntent.Locate && action == "fish" && purpose == null) purpose = "fish";
            action = previous?.Action ?? (intent == GoalIntent.Locate ? "observe" : action);
            if (intent == GoalIntent.Commission && finish == null) finish = SealedSiteFinish(run.Semantics);
            quantity = previous?.Quantity ?? quantity;
            if (!revised && action == "fish" && !args.ContainsKey("quantity"))
                quantity = run.Authority.FishingLimit(run.Semantics);
            string fishingFinish = previous?.FishingFinishCondition;
            if (action == "fish")
            {
                if (run.Authority.ForbidsFishing)
                { RejectChatTool(command, "玩家明确要求别钓鱼。", code: "fishing_effect"); return; }
                if (revised)
                {
                    if (fishType != 0 && fishType != previous.FishType ||
                        endWhenBlocked.HasValue && endWhenBlocked.Value != previous.EndFishingWhenBlocked)
                    { RejectChatTool(command, "修订须保留已确定的鱼种和收竿条件。", code: "fishing_effect"); return; }
                    fishType = previous.FishType;
                }
                else if (!TryResolveFishingEffect(run.Authority, fishType, endWhenBlocked, out fishType, out fishingFinish, out var effectDenial, run.Semantics))
                { RejectChatTool(command, effectDenial, code: "fishing_effect"); return; }
            }
            else if (fishType != 0 || endWhenBlocked.HasValue)
            { RejectChatTool(command, "鱼种和收竿条件适用于钓鱼委托。", code: "fishing_effect"); return; }
            if (run.Authority.MayCommissionFishing && (action != "fish" ||
                run.Authority.RequestsCoastalQuestFishing && run.Authority.QuestFishingQuantity != 1))
            {
                RejectChatTool(command, run.Authority.RequestsCoastalQuestFishing ? (run.Authority.QuestFishingQuantity == 1 ?
                    "请用已登记的渔夫任务鱼操作。" : CoastalQuestQuantityLimit) : "本条委托要求到场钓鱼。");
                return;
            }
            if (!CompatibleSitePurpose(action, purpose, intent == GoalIntent.Locate))
            { RejectChatTool(command, "purpose 与行动不一致。钓鱼用 fish，调查用 observe，前往或等待用 stand，也可以省略。"); return; }
            if (intent == GoalIntent.Commission && run.RequiresSiteStandby && action != "stay" && finish != "stay")
            { RejectChatTool(command, "本条委托要求到现场等候，请保留该收尾。"); return; }
            string groundedOcean = intent == GoalIntent.Locate ? ChatAuthority.ChatOceanDestination(subject) : run.Authority.CoastForSiteAction(action);
            if (String.IsNullOrWhiteSpace(subject) || !revised && intent == GoalIntent.Locate && !run.Authority.GroundsLocationQuery(subject) ||
                action != "arrive" && action != "stay" && action != "fish" && action != "observe" && action != "survey" ||
                finish == "stay" && (action == "fish" && quantity == 0 && fishingFinish == null || action == "observe") ||
                action != "fish" && quantity != 0 || action == "fish" && !revised && !run.Authority.FishingQuantity(quantity, run.Semantics) ||
                intent != GoalIntent.Locate && (action == "observe" ||
                    evidence != null && !run.Authority.ContainsRaw(evidence) ||
                    run.Authority.WorldSite != null))
            { RejectChatTool(command, ChatAuthority.Denied); return; }

            biome = previous?.Biome ?? NormalizeSiteBiome(biome);
            liquid = previous?.Liquid ?? liquid;
            if (intent == GoalIntent.Commission)
            {
                string effect = IsSiteStandby(action, finish) && run.Semantics?.Effects.Any(grant => grant.Effect == "move_to") == true ?
                    "move_to" : SiteSemanticEffect(action);
                var requestedBiome = run.Semantics?.UniqueScopeValue(effect, "biome") as string;
                if (biome == null && requestedBiome != null &&
                    SiteBiomes.Any(entry => entry.Key == requestedBiome && NamesBiome(run.PlayerText, entry)))
                    biome = requestedBiome;
                var requestedLiquid = run.Semantics?.UniqueScopeValue(effect, "liquid") as string;
                if (liquid == null && NamedChatLiquid(run.PlayerText) == requestedLiquid)
                    liquid = requestedLiquid;
            }
            // An exact named lookup is a reference to a saved world object.
            // Its name does not turn it into a generic liquid/biome query.
            bool exactLookup = intent == GoalIntent.Locate && biome == null && liquid == null &&
                run.Authority.ContainsRaw(subject) && ExactChatDestinations(subject, run.Anchor).Any();
            var siteGrant = intent == GoalIntent.Commission ? run.Semantics?.Effects.FirstOrDefault() : null;
            if (!revised && !exactLookup &&
                !ResolvePlayerSiteConditions(run, ref biome, ref liquid, out var siteDenial, intent == GoalIntent.Locate, action == "fish", siteGrant))
            { RejectChatTool(command, siteDenial, code: "site_constraint"); return; }
            relative = relative ?? previous?.RelativeTo ?? namedOrigin ?? "companion";
            var primaryGrant = run.Semantics?.Effects.FirstOrDefault();
            string referenceGrant = primaryGrant == null ? null : StepText(primaryGrant.Scope, "reference");
            string statedSite = referenceGrant?.StartsWith("site:", StringComparison.Ordinal) == true ? referenceGrant : null;
            string checkedSite = null;
            if (intent == GoalIntent.Commission)
            {
                if (statedSite != null && run.SiteLookups.ContainsKey(statedSite)) checkedSite = statedSite;
                else if (statedSite == null) checkedSite = run.SiteLookup?.Value;
            }
            if (statedSite != null && statedSite == previous?.ChosenSite) checkedSite = statedSite;
            if (statedSite != null && checkedSite == null && statedSite != previous?.ChosenSite)
            { RejectChatTool(command, "已指定的现场凭据不可用，请重新核实原地点。", code: "site_witness"); return; }
            if (intent == GoalIntent.Commission && !AllowsSiteEffect(run, action, subject, biome, liquid, finish, quantity, radius, relative, fishType,
                reference: reference, purpose: purpose, site: checkedSite, finishWhen: fishingFinish))
            { RejectChatTool(command, ChatAuthority.Denied, code: "player_effect"); return; }
            string coast = previous?.Coast ?? groundedOcean;
            if (!revised && intent != GoalIntent.Locate && (biome != null || liquid != null) &&
                !run.Authority.DescribesNativeSite() &&
                !(biome != null && SiteBiomes.Any(row => row.Key == biome && NamesBiome(run.PlayerText, row)) ||
                    liquid != null && NamedChatLiquid(run.PlayerText) == liquid ||
                    intent == GoalIntent.Commission && AllowsSiteEffect(run, action, subject, biome, liquid, finish, quantity,
                        radius, relative, fishType, requireSelector: true, reference: reference, purpose: purpose, site: checkedSite,
                        finishWhen: fishingFinish)))
            { RejectChatTool(command, "本条消息没有可指向这个群系或水域的地点。", code: "site_reference"); return; }
            if (coast != null && (radius > 0 || biome != null && biome != "ocean" || liquid != null && liquid != "water"))
            { RejectChatTool(command, "该海岸的钓鱼路线无法同时满足这组范围或水域条件，队友还没出发。"); return; }
            if (coast != null) biome = "ocean";
            int ore = previous?.Ore ?? -1;
            bool namedPlace = biome == null && liquid == null && run.Authority.ContainsRaw(subject) &&
                ExactChatDestinations(subject, run.Anchor).Any();
            if (material != null && (revised || intent != GoalIntent.Locate && action != "survey" || liquid != null || purpose == "fish" ||
                !TryChatSearchOre(material, out ore) || !TryChatSearchOre(subject, out int actualOre) || actualOre != ore))
            { RejectChatTool(command, "不能从本条消息确定要找哪种原版矿物。"); return; }
            if (material == null && intent == GoalIntent.Locate && liquid == null && purpose != "fish" && !namedPlace &&
                TryChatSearchOre(subject, out int inferredOre)) ore = inferredOre;
            if (!namedPlace && !revised && ore < 0)
            {
                // A Shimmer liquid sighting can use a dry landing tile.
                if (liquid == null && action == "fish") liquid = "water";
            }
            if (biome == "shimmer" && liquid == null && action != "fish" && purpose != "fish")
            {
                biome = null;
                liquid = "shimmer";
            }
            if (liquid != null && liquid != "water" && liquid != "honey" && liquid != "lava" && liquid != "shimmer" ||
                action == "fish" && liquid == "shimmer" || biome == "unknown" ||
                !namedPlace && !revised && biome == null && liquid == null && ore < 0)
            { RejectChatTool(command, "当前目标的液体条件与活动不符。"); return; }
            if (relative != "companion" && relative != "here" && relative != "selected" && relative != "reference")
            { RejectChatTool(command, "没有可用的距离参照。"); return; }
            if (namedOrigin != null && namedOrigin != relative)
            { RejectChatTool(command, "距离参照与本条消息里的位置不一致。"); return; }
            if (relative == "reference" && String.IsNullOrWhiteSpace(reference ?? previous?.Reference) ||
                relative != "reference" && reference != null || reference != null &&
                (!run.Authority.ContainsRaw(referenceCue) || !ExactChatDestination(reference, referenceCue)))
            { RejectChatTool(command, "地点参照与指定方式不符。"); return; }
            var goal = new ChatGoal
            {
                Boundary = run.Boundary, MessageId = previous?.MessageId ?? run.Id, Version = revised ? previous.Version + 1 : 1,
                Id = previous?.Id ?? (run.Intent == intent && run.Goal?.TaskId == Guid.Empty ? run.Goal.Id : Guid.NewGuid()),
                Anchor = revised && !changedOrigin ? previous.Anchor : run.Anchor,
                Subject = subject, RawEvidence = previous?.RawEvidence ?? run.PlayerText, Action = action,
                HistoryTextRetired = previous?.HistoryTextRetired == true, Finish = finish ?? previous?.Finish,
                ForbidWormhole = forbidWormhole == true || run.Authority.ForbidsWormhole ||
                    previous?.ForbidWormhole == true && run.Semantics?.WormholePermission != "allow",
                QuestFish = previous?.QuestFish ?? run.Authority.RequestsCoastalQuestFishing,
                Biome = biome, Liquid = liquid, Ore = ore, RelativeTo = relative, Coast = coast,
                Permission = previous?.Permission ?? run.Authority, PlayerPermission = previous?.PlayerPermission ?? run.Semantics,
                Reference = relative == "reference" ? reference ?? previous?.Reference : null,
                SearchPurpose = purpose ?? previous?.SearchPurpose,
                Nearest = selection == "nearest" || run.Authority.RequestsNearestSurvey || previous?.Nearest == true,
                Radius = revised && !args.ContainsKey("radius") ? previous.Radius : radius,
                Quantity = quantity, FishType = previous?.FishType ?? fishType,
                FishingFinishCondition = fishingFinish,
                TravelMethod = previous?.TravelMethod ?? CompanionTravelMethod.Automatic,
                SourcePylon = previous?.SourcePylon,
                DestinationPylon = previous?.DestinationPylon,
                CurrentCost = previous?.CurrentCost,
                ChosenSite = previous?.ChosenSite,
                RevisionTaskId = revisionTask,
                PriorPlace = previous?.PriorPlace ?? run.Authority.PriorShimmer,
                PriorPoint = previous?.PriorPoint ?? run.Authority.PriorShimmerPoint,
                Progress = "已记下要找「" + subject + "」，还没有核实地点。"
            };
            if (run.Authority.ReferencesLastShimmer && !goal.PriorPoint.HasValue)
            { RejectChatTool(command, "发话时没有可确认的上一次微光池记录。"); return; }
            // Only a separately authorized goal can consume a prior lookup.
            // The native witness still has to match the full admitted selectors.
            if (goal.ChosenSite != null && (statedSite != null && statedSite != goal.ChosenSite ||
                !TryChatSite(goal.ChosenSite, actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose,
                    goal.RelativeTo, goal.Reference, goal.Radius, goal.Ore) || !HasCurrentFixedSite(actor, goal.ChosenSite)))
            { RejectChatTool(command, "原委托已指定现场，请重新核实原地点。", code: "site_constraint"); return; }
            if (checkedSite != null && run.SiteLookups.TryGetValue(checkedSite, out var observation) &&
                TryChatSite(checkedSite, actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose,
                    goal.RelativeTo, goal.Reference, goal.Radius, goal.Ore) &&
                (statedSite == null || HasCurrentFixedSite(actor, checkedSite)))
            {
                goal.SiteObservation = observation;
                if (statedSite != null) goal.ChosenSite = checkedSite;
            }
            else if (statedSite != null && statedSite != goal.ChosenSite)
            { RejectChatTool(command, "已指定的现场凭据与本次地点条件不符，请重新核实原地点。", code: "site_constraint"); return; }
            if (previous != null)
            {
                // Keep the accepted goal untouched until its replacement has
                // a native receipt. Only the pending site selectors change.
                goal.PreviousTasks.AddRange(previous.PreviousTasks);
                goal.PlanOrigins.AddRange(previous.PlanOrigins);
                goal.PlanOrigins.Add((run.Id, run.PlayerText));
            }
            if (intent != GoalIntent.Locate || run.Goal == null || run.Intent == GoalIntent.Locate)
            {
                run.Intent = intent;
                run.Goal = goal;
                if (intent != GoalIntent.Locate) run.Conversation.PendingGoal = goal;
            }
            if (intent == GoalIntent.Commission)
            {
                run.OnsiteRejection = null;
                Volatile.Write(ref run.OnsiteReady, 1);
                if (commit == true)
                {
                    StartChatGoal(ForwardChatTool(command, "start_local_task", NoOperationArguments), actor);
                    return;
                }
            }
            ReplyToGoal(command, goal.Progress, official: true);
        }

        private void FindChatGame(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var args = command.Call.Arguments;
            if (!ChatFields(args, "kind", "operation", "arguments") || !ChatString(args, "kind", 16, out string kind) ||
                !ChatString(args, "operation", 64, out string operation) || !ReadTaskArguments(args, out var arguments))
            { RejectChatTool(command, "请指定要查询的资料。"); return; }

            switch (kind)
            {
                case "sites" when operation == null:
                    var goal = run.Goal ?? run.ResumeGoal;
                    if (goal == null || arguments.Count != 0 && run.ResumeGoal == null)
                    { FindInitialChatSite(command, actor, arguments); return; }
                    if (arguments.Count != 0)
                    { RejectChatTool(command, "后台只查看已受理的地点条件，请省略 arguments。"); return; }
                    var found = QueryChatGoalSite(run, goal, actor);
                    RememberChatSiteLookup(run, actor, found);
                    string evidence = goal.HistoryTextRetired ? RetainedGoalSiteEvidence(found, actor) :
                        found.Detail + (found.Value == null ? "" : "\n地点凭据：" + found.Value);
                    bool queryError = found.State == "rejected" || found.State == "failed";
                    string fact = NativeObservationEvidence("query_sites", found);
                    if (SiteEvidenceUnchanged(goal.SiteObservation, found))
                    {
                        goal.SiteObservation = found;
                        command.Reply.TrySetResult(new LlmToolResult(command.Call.Id, evidence, queryError,
                            recoveryFact: ShortChatFact(goal.HistoryTextRetired ? evidence : goal.Progress), repeated: true, factIdentity: fact));
                        return;
                    }
                    goal.SiteObservation = found;
                    goal.Progress = SiteChatProgress(goal, found);
                    if (run.Intent == GoalIntent.Locate && !queryError &&
                        (goal.Liquid != null || goal.Biome != null || goal.Ore >= 0 || found.Completed == 1 && found.Value != null))
                        RememberChatProposal(run, goal, actor);
                    CompleteChatQuery(command, evidence, goal.HistoryTextRetired ? evidence : goal.Progress,
                        error: queryError, evidenceChanged: true, evidence: fact);
                    return;
                case "capabilities" when operation == null && arguments.Count == 0:
                    string overview = ChatCapabilityOverview();
                    CompleteCapabilityQuery(command, "overview", overview, null);
                    return;
                case "details" when operation != null && arguments.Count == 0:
                    if (ChatCapabilities().TryGetValue(operation, out var detail))
                    {
                        bool continuing = run.ResumeGoal != null;
                        if (continuing && !detail.VisibleWhileContinuing)
                        { RejectChatTool(command, "后台只能观察或提交当前目标剩余的原版步骤。"); return; }
                        string scopedHelp = operation == "move_to" || operation == "stand_by" ? SiteStandbySubmissionHint(run) : null;
                        CompleteCapabilityQuery(command, "chat-detail:" + operation,
                            detail.Details(continuing) + (scopedHelp == null ? "" : "\n" + scopedHelp), null);
                    }
                    else if (!DispatchChatTaskTool(ForwardChatTool(command, "describe_capability", new Dictionary<string, object> { ["operation"] = operation })))
                        RejectChatTool(command, "没有找到相关能力。");
                    return;
                case "observe" when operation != null:
                case "tool" when operation != null:
                    InvokeChatCapability(command, operation, arguments, read: true);
                    return;
            }
            RejectChatTool(command, "这项查询或其参数不可用。");
        }

        private void FindInitialChatSite(ChatCommand command, Actor actor, IReadOnlyDictionary<string, object> arguments)
        {
            var run = command.Run;
            if (!ChatFields(arguments, "biome", "liquid", "purpose", "relative_to", "reference", "radius", "ore_type", "limit") ||
                !ChatString(arguments, "biome", 24, out string biome) ||
                !ChatString(arguments, "liquid", 16, out string liquid))
            { RejectChatTool(command, "地点查询只接受 query_sites 的查找条件。", code: "site_selector"); return; }

            var siteEffects = run.Semantics?.Effects.Where(grant =>
                grant.Effect == "stand_by" || grant.Effect == "move_to" ||
                grant.Effect == "fish_at" || grant.Effect == "investigate_site").ToArray();
            if (siteEffects?.Length == 2 && siteEffects.Any(grant => grant.Effect == "stand_by" && StepText(grant.Scope, "destination") == "site") &&
                siteEffects.Any(grant => grant.Effect == "move_to"))
                siteEffects = siteEffects.Where(grant => grant.Effect == "move_to").ToArray();
            var selectors = arguments.ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);
            var possible = siteEffects?.Where(grant => grant.Scope.All(pair =>
                pair.Key != "biome" && pair.Key != "liquid" && pair.Key != "radius" && pair.Key != "reference" ||
                !selectors.TryGetValue(pair.Key, out var actual) || Equals(actual, pair.Value))).Take(2).ToArray();
            var selected = siteEffects?.Length == 1 ? siteEffects[0] : possible?.Length == 1 ? possible[0] : null;
            string effect = selected?.Effect;
            if (effect != null)
            {
                foreach (string field in new[] { "biome", "liquid", "purpose", "relative_to", "reference", "radius" })
                    if (selected.Scope.TryGetValue(field, out var value) &&
                        !(field == "reference" && value is string target && target.StartsWith("site:", StringComparison.Ordinal)) &&
                        !Preserve(field, value))
                    { RejectChatTool(command, "查找条件与当前玩家已指定的地点范围不一致。", code: "site_constraint"); return; }
            }
            var source = selected?.SourceAuthority ?? (siteEffects?.Length > 1 ? null : run.Authority);
            string origin = source == null ? null : ExplicitSiteOrigin(source.GameRequestText);
            if (origin != null && !Preserve("relative_to", origin) ||
                source?.LocalSearchRadius is int radius && !Preserve("radius", radius))
            { RejectChatTool(command, "请按玩家消息中的参照点和搜索距离查询。", code: "site_constraint"); return; }

            biome = NormalizeSiteBiome(StepText(selectors, "biome"));
            liquid = StepText(selectors, "liquid");
            if (biome == "shimmer" && liquid == null) { biome = null; liquid = "shimmer"; }
            if (!ResolvePlayerSiteConditions(run, ref biome, ref liquid, out var denial, fishing: effect == "fish_at", grant: selected))
            { RejectChatTool(command, denial, code: "site_constraint"); return; }
            if (biome == null) selectors.Remove("biome");
            else selectors["biome"] = biome;
            if (liquid != null) selectors["liquid"] = liquid;
            if (!selectors.ContainsKey("purpose"))
                selectors["purpose"] = effect == "fish_at" ? "fish" : effect == "stand_by" || effect == "move_to" ? "stand" : "observe";
            if (!selectors.ContainsKey("relative_to")) selectors["relative_to"] = "companion";
            if ((StepText(selectors, "relative_to") == "reference") != selectors.ContainsKey("reference") ||
                selectors.ContainsKey("reference") && String.IsNullOrWhiteSpace(StepText(selectors, "reference")))
            { RejectChatTool(command, "地点引用只用于 relative_to=reference，并且须为实际地点引用。", code: "site_selector"); return; }
            if (biome == null && liquid == null && !selectors.ContainsKey("ore_type") && !selectors.ContainsKey("reference") &&
                StepText(selectors, "purpose") != "fish")
            {
                RejectChatTool(command, "这里还没有可规范化的地点条件。请在 find_game 的 kind=sites、arguments 中" +
                    "用 query_sites 的 liquid、biome、ore_type 或地点参照指定要查的对象。查找不接单。", code: "site_selector");
                return;
            }

            var found = ReadChatTaskObservation(TaskIdentity(run.Boundary), "query_sites", selectors, run.Anchor);
            bool error = found.State == "rejected" || found.State == "failed";
            RememberChatSiteLookup(run, actor, found);
            string text = found.Detail + (found.Value == null ? "" : "\n地点凭据：" + found.Value) +
                "\n实际查询 query_sites，条件 " + String.Join("，", selectors.Select(field => field.Key + "=" + field.Value)) +
                "。这次只读查看，未受理行动。";
            if (!error && run.Semantics?.Act == "commission")
                text += "\n" + (SiteStandbySubmissionHint(run) ??
                    "若需执行本条已封存的委托，用 interpret_goal(intent=commission)，填写原话指向的 subject、action 和同一地点条件。" +
                    "可以在条件完整时用 commit=true，或登记后用 start_local_task 及同条件的地点凭据。");
            CompleteChatQuery(command, text, SiteChatSummary(found, locations: true), error: error,
                evidence: NativeObservationEvidence("query_sites", found));

            bool Preserve(string field, object value)
            {
                if (selectors.TryGetValue(field, out var supplied))
                    return field == "biome" && supplied is string proposed && value is string requested ?
                        NormalizeSiteBiome(proposed) == NormalizeSiteBiome(requested) : Equals(supplied, value);
                selectors[field] = value;
                return true;
            }
        }

        private void RememberChatSiteLookup(ChatRun run, Actor actor, CompanionTaskOutcome found)
        {
            if (found.State != "succeeded" || !TryResolveSite(found.Value, actor, out var witness)) return;
            run.SiteLookup = found;
            Record(found.Value);
            foreach (var option in witness.QueryOptions ?? Array.Empty<SiteCandidate>())
                Record(RememberSite(actor, witness.Spec, option, witness.FixedOption));

            void Record(string reference)
            {
                if (!run.SiteLookups.ContainsKey(reference))
                {
                    run.SiteLookupOrder.Enqueue(reference);
                    run.SiteLookupTurns[reference] = Volatile.Read(ref run.Progress)?.ModelTurns ?? 0;
                }
                run.SiteLookups[reference] = found;
                if (run.SiteLookupOrder.Count > 128)
                {
                    string retired = run.SiteLookupOrder.Dequeue();
                    run.SiteLookups.Remove(retired);
                    run.SiteLookupTurns.Remove(retired);
                }
            }
        }

        private static bool ChatSiteReferenceDelivered(ChatRun run, string reference) =>
            run.SiteLookupTurns.TryGetValue(reference, out int firstSeen) &&
            firstSeen < (Volatile.Read(ref run.Progress)?.ModelTurns ?? 0);

        private void StartChatGoal(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var args = command.Call.Arguments;
            if (!ChatFields(args, "site", "operation", "arguments", "title", "steps") || !ChatString(args, "site", 64, out string site) ||
                !ChatString(args, "operation", 64, out string operation) || !ReadTaskArguments(args, out var arguments))
            { RejectChatTool(command, "任务参数不完整。"); return; }

            if (args.ContainsKey("steps"))
            {
                if (args.ContainsKey("site") || args.ContainsKey("operation") || args.ContainsKey("arguments") || !ReadTaskSteps(args, out var plan) ||
                    !ChatString(args, "title", 100, out var titleText))
                { RejectChatTool(command, "请提交一组有效的计划步骤。"); return; }
                if (plan.Any(step => WrongCeaseFireOperation(run, step.Operation)))
                { RejectCeaseFireOperation(command); return; }
                SubmitChatTask(command, TaskIdentity(run.Boundary), titleText ?? "队友任务", plan);
                return;
            }
            if (operation != null)
            {
                if (WrongCeaseFireOperation(run, operation))
                { RejectCeaseFireOperation(command); return; }
                if (operation == "move_to" && (args.ContainsKey("site") || arguments.ContainsKey("site")))
                {
                    string scopedHelp = SiteStandbySubmissionHint(run);
                    RejectChatTool(command, "move_to 用 arguments.destination=site 和 arguments.reference 引用已核实的地点。" +
                        (scopedHelp == null ? "" : "\n" + scopedHelp), code: "site_move_arguments",
                        publicReason: "这次提交没能把地点凭据交给前往动作，队友还没有出发。");
                    return;
                }
                if (args.ContainsKey("site") || args.ContainsKey("title")) { RejectChatTool(command, "地点凭据请放入该能力的参数。"); return; }
                InvokeChatCapability(command, operation, arguments, read: false);
                return;
            }

            var goal = run.Goal ?? run.ResumeGoal;
            if (args.ContainsKey("arguments") || args.ContainsKey("title") || args.ContainsKey("operation") ||
                !run.Anchor.Valid || goal == null || goal.Cancelled ||
                String.IsNullOrWhiteSpace(goal.RawEvidence) || run.ResumeGoal == null && run.Intent != GoalIntent.Commission && run.Intent != GoalIntent.Revise &&
                    run.Intent != GoalIntent.Investigate && run.Intent != GoalIntent.Return)
            { RejectChatTool(command, ChatAuthority.Denied); return; }
            if (run.ResumeGoal != null)
            {
                ContinueSiteGoal(command, actor, goal, site);
                return;
            }
            if (goal.TaskId != Guid.Empty)
            { ReplyToGoal(command, ExplainChatGoal(run, goal), official: true, repeated: true); return; }
            if (!(goal.Action == "return" ? ReturnTaskCurrent(actor, goal.RevisionTaskId) : RevisionTaskCurrent(actor, goal.RevisionTaskId)))
            { BlockChatGoal(command, goal, "原任务已经结束，这次调整没有开始。"); return; }
            if (run.Intent == GoalIntent.Revise && (run.Conversation.Goal?.Id != goal.Id ||
                run.Conversation.Goal.Version != run.GoalVersionAtSend || run.Conversation.ControlEpoch != run.StartingControlEpoch))
            { BlockChatGoal(command, goal, "原委托自发话后已有变化，请先查询当前进度。"); return; }
            if (goal.FromProposal)
            {
                if (!ChatProposalCurrent(run.Proposal, run.Boundary) || run.Conversation.ControlEpoch != run.StartingControlEpoch)
                { BlockChatGoal(command, goal, "刚才的调查线索已经失效，队友还没出发。"); return; }
            }

            if (goal.ChosenSite != null && site != null && site != goal.ChosenSite || goal.ChosenSite == null &&
                site != null && site != goal.SiteObservation?.Value && !run.SiteLookups.ContainsKey(site) &&
                (!goal.FromProposal || site != run.Proposal?.Goal.SiteObservation?.Value))
            { BlockChatGoal(command, goal, "这处地点缺少当前委托的现场凭据，队友还没出发。", "site_witness"); return; }
            site = goal.ChosenSite ?? site ?? goal.SiteObservation?.Value;
            if (goal.ChosenSite != null && !HasCurrentFixedSite(actor, goal.ChosenSite))
            { BlockChatGoal(command, goal, "选定地点的资源已变化或无法核实，队友还没出发。"); return; }
            // The model supplies intent, never the native plan or an arbitrary
            // reference. The host builds only ordinary, bounded actions here.
            IReadOnlyList<CompanionTaskStep> steps;
            var taskAnchor = goal.Anchor;
            if (goal.Action == "return")
            {
                steps = new[] { new CompanionTaskStep("move_to", new Dictionary<string, object> { ["destination"] = "owner" }) };
            }
            else if (goal.Coast != null)
            {
                var destination = new Dictionary<string, object> { ["destination"] = goal.Coast };
                if (goal.Action == "fish")
                {
                    destination["quantity"] = goal.Quantity;
                    AddFishingEffect(goal, destination);
                }
                if (goal.QuestFish) destination["quest_fish"] = true;
                var move = new CompanionTaskStep(goal.Action == "fish" ? "fish_at" : "move_to", destination);
                steps = goal.Finish == "stay" || goal.Action == "stay" ?
                    new[] { move, new CompanionTaskStep("stand_by", NoOperationArguments) } : new[] { move };
            }
            else if (goal.PriorPlace != null && goal.Action != "survey")
            {
                if (!CurrentPriorChatPlace(goal, out _))
                { BlockChatGoal(command, goal, "发话时记录的微光池已无法确认，队友还没出发。"); return; }
                if (!WithinChatSiteRange(actor, goal, goal.PriorPlace))
                { BlockChatGoal(command, goal, ChatSiteRangeMiss(goal)); return; }
                if (goal.End != "arrive" && goal.End != "stay")
                { BlockChatGoal(command, goal, "这处记录目前只能用于前往或留守。"); return; }
                taskAnchor = new FishingAnchor(goal.Anchor, goal.PriorPlace, goal.PriorPoint.Value);
                var move = new CompanionTaskStep("move_to", new Dictionary<string, object>
                { ["destination"] = "memory", ["reference"] = goal.PriorPlace });
                steps = goal.End == "stay" ? new[] { move, new CompanionTaskStep("stand_by", NoOperationArguments) } : new[] { move };
            }
            else if (goal.Biome == null && goal.Liquid == null && goal.Ore < 0)
            {
                var found = site == null ? QueryChatGoalSite(run, goal, actor) : null;
                site = site ?? found?.Value;
                if (site == null || !ExactChatDestination(site, goal.Subject) || goal.End == "observe")
                { BlockChatGoal(command, goal, goal.Radius > 0 ? found?.Detail ?? ChatSiteRangeMiss(goal) : "还缺少能查实这处地点的条件，队友还没出发。"); return; }
                if (goal.Radius > 0)
                {
                    if (!TryChatSiteWithinRange(actor, goal, site, out var point))
                    { BlockChatGoal(command, goal, ChatSiteRangeMiss(goal)); return; }
                    // The next native update revalidates this exact point.
                    // Editing a marker between admission and travel cannot widen the area.
                    taskAnchor = new FishingAnchor(goal.Anchor, site, point);
                }
                var destination = new Dictionary<string, object> { ["destination"] = "reference", ["reference"] = site };
                if (goal.Action == "fish") AddFishingEffect(goal, destination);
                var move = new CompanionTaskStep(goal.End == "fish" ? "fish_at" : "move_to", destination);
                steps = goal.End == "stay" || goal.Finish == "stay" ?
                    new[] { move, new CompanionTaskStep("stand_by", NoOperationArguments) } : new[] { move };
            }
            else
            {
                if (site != null && !TryChatSite(site, actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo, goal.Reference, goal.Radius, goal.Ore))
                {
                    if (goal.ChosenSite != null || goal.Action != "survey" && !goal.FromProposal)
                    { BlockChatGoal(command, goal, "选定地点的现场情况已变化，队友还没出发。", "site_witness"); return; }
                    site = null; // The scoped survey may re-observe after a clue expires.
                }
                var selectors = ChatSiteSelectors(goal);
                bool verifyBeforeStay = goal.FromProposal && goal.Action == "stay";
                selectors["finish"] = goal.Action == "survey" || verifyBeforeStay ? "survey" : goal.End;
                if (site != null) selectors["site"] = site;
                if (goal.Action == "fish") AddFishingEffect(goal, selectors);
                var investigate = new CompanionTaskStep("investigate_site", selectors);
                steps = verifyBeforeStay || (goal.Action == "fish" || goal.Action == "survey") && goal.Finish == "stay" ?
                    new[] { investigate, new CompanionTaskStep("stand_by", NoOperationArguments) } : new[] { investigate };
            }
            string title = goal.Action == "return" ? "返回玩家身边" : goal.Action == "survey" ? "现场调查「" + goal.Subject + "」" + (goal.Finish == "stay" ? "并原地等候" : "") :
                goal.End == "fish" ? "去「" + goal.Subject + "」钓鱼" : goal.End == "stay" ? "去「" + goal.Subject + "」等你" :
                goal.End == "observe" ? "调查「" + goal.Subject + "」" : "前往「" + goal.Subject + "」";
            if (FinishesWithReturn(goal.Finish)) steps = steps.Concat(new[] { ReturnToOwnerStep() }).ToArray();
            if (goal.Finish == "return_and_stay")
                steps = steps.Concat(new[] { new CompanionTaskStep("stand_by", NoOperationArguments) }).ToArray();
            SubmitChatTask(command, TaskIdentity(run.Boundary), title, steps, goal, taskAnchor);
        }

        private static bool WrongCeaseFireOperation(ChatRun run, string operation) =>
            (operation == "stop_activity" || operation == "stop_task") &&
            run.Semantics?.Effects.Any(grant => grant.Effect == "cease_fire") == true &&
            !run.Semantics.Effects.Any(grant => grant.Effect == operation);

        private static void RejectCeaseFireOperation(ChatCommand command) => RejectChatTool(command,
            "停火步骤用 operation=cease_fire。其余已封存的动作照原顺序一起提交。", code: "cease_fire_arguments",
            publicReason: "这次提交没有正确申请停火，其他动作也尚未受理。");

        private static string SiteStandbySubmissionHint(ChatRun run, bool beforeLookup = false)
        {
            var effects = run.Semantics?.Effects;
            if ((!beforeLookup && run.SiteLookups.Count == 0) || run.Semantics?.Act != "commission") return null;
            for (int index = 0; index < effects.Count; index++)
            {
                if (!TrySiteExpansion(effects, index, "arrive", "stay", run.RequiresSiteStandby, out int next)) continue;
                if (!run.RequiresSiteStandby && !effects.Skip(index).Take(next - index).Any(grant =>
                    StepText(grant.Scope, "destination") == "site" || NamesSiteSelector(grant.Scope) ||
                    StepText(grant.Scope, "reference")?.StartsWith("site:", StringComparison.Ordinal) == true)) continue;
                bool composite = index != 0 || next != effects.Count;
                if (beforeLookup && !composite) continue;
                return "这次已封存前往指定地点并在当地等候。" +
                    (run.SiteLookups.Count == 0 ? "可用 find_game 的 sites 查询可站立地点。" : "") +
                    "用 start_local_task 的 steps 一次提交整个有序委托。" +
                    "前往步骤用 operation=move_to、arguments.destination=site、arguments.reference 填已核实的地点凭据，" +
                    "随后用 operation=stand_by。" +
                    (effects.Any(grant => grant.Effect == "cease_fire") ? "停火步骤用 operation=cease_fire。" : "") +
                    (composite ? "同组保留此前和此后的其他已封存步骤及顺序。" : "");
            }
            return null;
        }

        private static bool TryChatOre(string name, out int type)
        {
            type = -1;
            if (String.IsNullOrWhiteSpace(name)) return false;
            var matches = ContentSamples.ItemsByType.Values.Where(item => item.createTile >= 0 && item.createTile < TileID.Count &&
                TileID.Sets.Ore[item.createTile] && NativeKnowledgeQuery.NameMatches(item, name.Trim())).Select(item => item.createTile).Distinct().Take(2).ToArray();
            if (matches.Length != 1) return false;
            type = matches[0];
            return true;
        }

        private static bool TryChatSearchOre(string name, out int type)
        {
            if (TryChatOre(name, out type)) return true;
            if (NamesSite(name, "ore") || NamesSite(name, "ores") || NamesSite(name, "矿"))
            { type = AnySiteOre; return true; }
            return false;
        }

        private void RememberChatProposal(ChatRun run, ChatGoal goal, Actor actor)
        {
            if (!TryResolveSite(goal.SiteObservation?.Value, actor, out var observed)) observed = null;
            run.Conversation.Proposal = new ChatSiteProposal
            {
                Goal = goal,
                Scope = observed?.Spec, Options = observed?.QueryOptions
            };
        }

        private static bool ChatProposalCurrent(ChatSiteProposal proposal, ChatBoundary boundary) =>
            proposal != null && SameModelGoal(proposal.Goal.Boundary, boundary);

        private static bool SameGoalWorld(ChatBoundary observed, ChatBoundary current) =>
            observed.Owner == current.Owner && observed.Profile == current.Profile && observed.WorldSession == current.WorldSession &&
            observed.DataEpoch == current.DataEpoch;

        private static bool SameModelGoal(ChatBoundary observed, ChatBoundary current) =>
            observed.Connection == current.Connection && SameGoalWorld(observed, current);

        private static string SurveyNotDeparted(ChatGoal prior) => prior.SiteObservation.Completed > 0 ?
            "查到了「" + prior.Subject + "」的线索，队友这次还没出发。" :
            "还没有查实「" + prior.Subject + "」的位置，队友这次还没出发。";

        private static string SealedSiteFinish(PlayerSemantics semantics)
        {
            var effects = semantics?.Effects;
            if (effects == null || effects.Count == 0) return null;
            // The optional tool field may be omitted. The sealed order
            // still controls the finishing action of this same site goal.
            string finish = StepText(effects[0].Scope, "finish");
            if (finish == "stay" || FinishesWithReturn(finish)) return finish;
            if (effects.Count >= 2 && effects[1].Effect == "move_to" &&
                StepText(effects[1].Scope, "destination") == "owner")
                return effects.Count == 3 && effects[2].Effect == "stand_by" ? "return_and_stay" : "return";
            return null;
        }

        private void InterpretPreviousSite(ChatCommand command, Actor actor, GoalIntent intent)
        {
            var run = command.Run;
            var args = command.Call.Arguments;
            if (intent != GoalIntent.Commission || !ChatString(args, "target", 8, out string target) || target != null && target != "previous" ||
                !ChatFields(args, "intent", "target", "action", "subject", "evidence", "action_evidence", "finish", "finish_evidence", "selection", "purpose", "quantity",
                    "biome", "liquid", "material", "forbid_wormhole", "commit", "item_type", "finish_if_blocked") ||
                !ChatString(args, "action", 8, out string action) ||
                !ChatString(args, "subject", 96, out string subject) || !ChatString(args, "evidence", 400, out string evidence) ||
                !ChatString(args, "action_evidence", 80, out string cue) || !ChatString(args, "finish", 16, out string finish) ||
                !ChatBool(args, "forbid_wormhole", out bool? restriction) || !ChatBool(args, "commit", out bool? commit) ||
                finish != null && finish != "stay" && !FinishesWithReturn(finish) ||
                !ChatString(args, "finish_evidence", 80, out string finishCue) || !ChatString(args, "selection", 8, out string selection) ||
                !PreviousSelection(selection) || !ChatString(args, "purpose", 8, out string purpose) ||
                !ReadChatInt(args, "quantity", 0, 0, 100, out int quantity) ||
                !ReadChatInt(args, "item_type", 0, 1, ItemID.Count - 1, out int fishType) ||
                !ChatBool(args, "finish_if_blocked", out bool? endWhenBlocked))
            { RejectChatTool(command, "接续前一个地点时填 target=previous 和本次 action。已有地点条件会沿用，无需重新填写地点参数。"); return; }
            if (!ChatProposalCurrent(run.Proposal, run.Boundary))
            { RejectChatTool(command, "前一个地点线索已经无法确认，请说一下要去查什么。队友还没出发。"); return; }
            var prior = run.Proposal.Goal;
            string ordinal = OrdinalSelection(selection) ? selection : null;
            bool shortChoice = run.Authority.BarePreviousOrdinal != null;
            if (shortChoice && !InheritSiteChoice(command, ordinal, evidence, cue, finishCue, ref action, ref finish, ref quantity)) return;
            if (!shortChoice && finish == null) finish = SealedSiteFinish(run.Semantics);
            if (!ReadPreviousTravelRestriction(command, restriction, out bool forbidWormhole)) return;
            if (action != "arrive" && action != "stay" && action != "survey" && action != "fish")
            { RejectChatTool(command, "请说明本次是前往、等候、调查还是钓鱼。队友还没出发。"); return; }
            if (!shortChoice && action == "fish" && !args.ContainsKey("quantity"))
                quantity = run.Authority.FishingLimit(run.Semantics);
            if (action != "fish" && (fishType != 0 || endWhenBlocked.HasValue))
            { RejectChatTool(command, "鱼种和收竿条件只适用于钓鱼委托。"); return; }
            if (!MatchPreviousSiteConditions(command, prior)) return;
            if (!MatchesRequestedStandby(run, prior, action, finish))
            { RejectChatTool(command, SiteStandbyRegistrationRequired); return; }
            bool questFish = run.Authority.RequestsCoastalQuestFishing;
            if (questFish)
            {
                if (run.Authority.QuestFishingQuantity != 1 || args.ContainsKey("quantity") && quantity != 1)
                { RejectChatTool(command, CoastalQuestQuantityLimit); return; }
                if (action != "fish" || prior.Coast != run.Authority.QuestFishingOcean)
                { RejectChatTool(command, "本条指定了海岸和原版任务鱼，请登记那个海岸。队友还没出发。"); return; }
                quantity = 1;
            }
            if (subject != null && subject != prior.Subject && !run.Authority.IsPreviousSitePhrase(subject) || !CompatibleSitePurpose(action, purpose, false) ||
                action == "fish" && (!shortChoice && !questFish && !run.Authority.FishingQuantity(quantity, run.Semantics) ||
                    prior.Liquid == "shimmer" || prior.Ore >= 0 || finish != null && quantity == 0 && run.Authority.FishingFinishCondition == null) ||
                action != "fish" && quantity != 0 || run.Authority.LocalSearchRadius.HasValue)
            { RejectChatTool(command, "本次行动或条件与刚才的地点不匹配。请保留该地点，或明确交代新的目标和条件。"); return; }
            // A previous lookup supplies a world fact. The player still has to link this turn's
            // action to it, even when the model leaves the optional evidence snippets out.
            if (!shortChoice && (!run.Authority.GroundGoalSource(evidence) ||
                !run.Authority.GroundPreviousSite(evidence, action, finish, ordinal) &&
                !(questFish && run.Authority.GroundsFishingDirective()) &&
                !(action == "survey" && ordinal == null &&
                  run.Authority.GroundsSurvey(evidence, cue, finish == "stay" ? finish : null, finishCue, out _))))
            {
                RejectChatTool(command, "这条消息需要明确说明对刚才那个地点要做什么。队友还没出发。"); return;
            }
            if (finish == null && action == "arrive" && run.Authority.RequestsStandby &&
                run.Authority.GroundPreviousSite(evidence, "stay", null, ordinal)) action = "stay";
            if (finish == null && action == "survey" && run.Authority.GroundPreviousSite(evidence, "survey", "stay", ordinal)) finish = "stay";
            if (!ConfirmProposalSelection(command, actor, action, finish, quantity, ordinal, forbidWormhole, out string chosen)) return;
            PreparePreviousGoal(command, actor, prior, action, finish, quantity, GoalIntent.Commission, selection == "nearest", chosen,
                forbidWormhole, questFish, commit == true, fishType, endWhenBlocked);
        }

        private void InterpretSurvey(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var args = command.Call.Arguments;
            var proposal = run.Proposal;
            if (!ChatFields(args, "intent", "target", "evidence", "action_evidence", "selection", "finish", "finish_evidence", "biome", "liquid", "material",
                    "forbid_wormhole") ||
                !ChatString(args, "target", 8, out string target) || target != null && target != "previous" ||
                !ChatString(args, "evidence", 400, out string evidence) || !ChatString(args, "action_evidence", 80, out string cue) ||
                !ChatString(args, "selection", 8, out string selection) || !PreviousSelection(selection) ||
                !ChatString(args, "finish", 16, out string finish) || finish != null && finish != "stay" && !FinishesWithReturn(finish) ||
                !ChatString(args, "finish_evidence", 80, out string finishCue) || !ChatBool(args, "forbid_wormhole", out bool? restriction))
            { RejectChatTool(command, ChatAuthority.Denied); return; }
            if (!ChatProposalCurrent(proposal, run.Boundary))
            { RejectChatTool(command, "刚才的地点线索已经无法确认，请说一下要去查什么。队友还没出发。"); return; }
            string ordinal = OrdinalSelection(selection) ? selection : null;
            if (run.Authority.BarePreviousOrdinal != null)
            {
                string action = "survey";
                int count = 0;
                if (!InheritSiteChoice(command, ordinal, evidence, cue, finishCue, ref action, ref finish, ref count)) return;
            }
            else
            {
                bool stays = finish == "stay";
                bool returns = FinishesWithReturn(finish);
                bool grounded = ordinal == null ? run.Authority.GroundsSurvey(evidence, cue, returns ? null : finish,
                    returns ? null : finishCue, out stays) : run.Authority.GroundPreviousSite(evidence, "survey", stays ? "stay" : null, ordinal);
                if (!grounded || returns && !run.Authority.RequestsQuestReturn)
                { RejectChatTool(command, ChatAuthority.Denied); return; }
                if (!returns) finish = stays ? "stay" : null;
            }
            if (!MatchesRequestedStandby(run, proposal.Goal, "survey", finish))
            { RejectChatTool(command, SiteStandbyRegistrationRequired); return; }
            if (!ReadPreviousTravelRestriction(command, restriction, out bool forbidWormhole)) return;
            if (!MatchPreviousSiteConditions(command, proposal.Goal) ||
                !ConfirmProposalSelection(command, actor, "survey", finish, 0, ordinal, forbidWormhole, out string chosen)) return;
            PreparePreviousGoal(command, actor, proposal.Goal, "survey", finish, 0,
                GoalIntent.Investigate, selection == "nearest", chosen, forbidWormhole);
        }

        private static bool ReadPreviousTravelRestriction(ChatCommand command, bool? supplied, out bool forbidWormhole)
        {
            var run = command.Run;
            if (run.Authority.BarePreviousOrdinal == null)
            {
                forbidWormhole = supplied == true || run.Authority.ForbidsWormhole || run.Proposal.Goal.ForbidWormhole;
                return true;
            }
            forbidWormhole = run.Proposal.ChoiceForbidWormhole;
            if (!supplied.HasValue || supplied.Value == forbidWormhole) return true;
            RejectChatTool(command, "只回答选项会沿用原委托的限制。队友还没出发。");
            return false;
        }

        private static bool InheritSiteChoice(ChatCommand command, string ordinal, string evidence, string cue, string finishCue,
            ref string action, ref string finish, ref int quantity)
        {
            var run = command.Run;
            var proposal = run.Proposal;
            // A bare answer confirms a destination only. The action is the
            // one already grounded before the same live question was shown.
            if (ordinal == null || ordinal != run.Authority.BarePreviousOrdinal || proposal.ChoiceAction == null ||
                action != null && action != proposal.ChoiceAction || finish != null && finish != proposal.ChoiceFinish ||
                command.Call.Arguments.ContainsKey("quantity") && quantity != proposal.ChoiceQuantity || finishCue != null ||
                evidence != null && !run.Authority.ContainsRaw(evidence) || cue != null && !run.Authority.ContainsRaw(cue))
            { RejectChatTool(command, "只回答选项会沿用原委托。要改变动作、数量或安排，请明确说明。队友还没出发。"); return false; }
            action = proposal.ChoiceAction;
            finish = proposal.ChoiceFinish;
            quantity = proposal.ChoiceQuantity;
            return true;
        }

        private static bool OrdinalSelection(string selection) => selection == "first" || selection == "second";

        private static bool PreviousSelection(string selection) => selection == null || selection == "nearest" || OrdinalSelection(selection);

        private static bool MatchesRequestedStandby(ChatRun run, ChatGoal location, string action, string finish)
        {
            string requested = run.RequestedStandbySite;
            if (requested == null) return true;
            if (action != "stay" && finish != "stay") return false;
            return MatchesExplicitSite(requested, location.Biome, location.Liquid, false) &&
                (SiteBiomes.Any(row => NamesBiome(requested, row)) || NamedChatLiquid(requested) != null ||
                    NamesSite(requested, location.Subject));
        }

        private static bool MatchPreviousSiteConditions(ChatCommand command, ChatGoal prior)
        {
            var args = command.Call.Arguments;
            if (!ChatString(args, "biome", 32, out string biome) || biome != null && NormalizeSiteBiome(biome) != prior.Biome)
            { RejectChatTool(command, "接续时沿用刚才地点的群系条件。要换群系，请明确交代新的地点。"); return false; }
            if (!ChatString(args, "liquid", 12, out string liquid) || liquid != null && liquid != prior.Liquid)
            { RejectChatTool(command, "接续时沿用刚才地点的液体条件。要换液体，请明确交代新的地点。"); return false; }
            if (!ChatString(args, "material", 64, out string material) || material != null &&
                (!TryChatSearchOre(material, out int ore) || ore != prior.Ore))
            { RejectChatTool(command, "接续时沿用刚才地点的矿物条件。要换矿物，请明确交代新的地点。"); return false; }
            return true;
        }

        private bool ConfirmProposalSelection(ChatCommand command, Actor actor, string action, string finish, int quantity, string ordinal,
            bool forbidWormhole, out string chosen)
        {
            var run = command.Run;
            var proposal = run.Proposal;
            chosen = null;
            if (proposal.DepartureDeclined)
            { RejectChatTool(command, "先前的委托已取消。地点线索仍可查看，请重新核实后再委托行动。"); return false; }
            if (ordinal != null)
            {
                string other = ordinal == "first" ? "second" : "first";
                if (!run.Authority.NamesSiteChoice(ordinal) || run.Authority.NamesSiteChoice(other))
                { RejectChatTool(command, "请登记玩家在这条消息里实际选定的一处地点。队友还没出发。"); return false; }
                var candidate = ordinal == "first" ? proposal.FirstChoice : proposal.SecondChoice;
                if (candidate == null || !proposal.Scope.HasValue)
                { RejectChatTool(command, "没有待选择的两处地点，请先查一下地点。队友还没出发。"); return false; }
                var scope = proposal.Scope.Value;
                if (!ActualSiteResource(candidate.Point, scope, false))
                { RejectChatTool(command, "你选的那一处已无法确认，请重新查看。队友还没出发。"); return false; }
                if (action == "fish") scope = new SiteSpec(scope.Biome, "fish", scope.Around, scope.Reference, scope.Liquid, scope.Radius, scope.Center, scope.Ore);
                chosen = RememberSite(actor, scope, candidate, fixedOption: true);
                return true;
            }
            if (run.Authority.NamesPreviousOrdinal)
            { RejectChatTool(command, "请登记玩家在这条消息里实际选的第一处或第二处。队友还没出发。"); return false; }
            if (run.Authority.ChoosesNearestPreviousSite) return true;
            var choices = proposal.SecondChoice != null ? (First: proposal.FirstChoice, Second: proposal.SecondChoice) :
                proposal.Scope.HasValue ? DistinctSurveyOptions(proposal.Scope.Value, proposal.Options) : default;
            if (choices.Second != null)
            {
                var prior = proposal.Goal;
                int fishType = run.Semantics?.UniqueScopeValue("fish_at", "item_type") is int item ? item : 0;
                if (!AllowsSiteEffect(run, action, prior.Subject, prior.Biome, prior.Liquid, finish, quantity,
                    prior.Radius, prior.RelativeTo, fishType, reference: prior.Reference, purpose: prior.Purpose,
                    finishWhen: run.Authority.FishingFinishCondition))
                { RejectChatTool(command, ChatAuthority.Denied, code: "player_effect"); return false; }
                Volatile.Write(ref run.OnsiteNeedsChoice, 1);
                run.Conversation.Proposal = new ChatSiteProposal { Goal = proposal.Goal,
                    Scope = proposal.Scope, Options = proposal.Options,
                    FirstChoice = choices.First, SecondChoice = choices.Second, ChoiceAction = action, ChoiceFinish = finish, ChoiceQuantity = quantity,
                    ChoiceMessageId = run.Id, ChoiceSource = run.PlayerText, ChoiceForbidWormhole = forbidWormhole,
                    ChoicePermission = run.Semantics };
                RejectChatTool(command, "已经核实两处相互独立的地点。" + ChoiceLocations(run.Conversation.Proposal) +
                    "你是指哪一处？队友还没出发。");
                return false;
            }
            return true;
        }

        private static string ChoiceLocations(ChatSiteProposal proposal) => "第一处在图格（" + proposal.FirstChoice.Point.X + "，" +
            proposal.FirstChoice.Point.Y + "），第二处在图格（" + proposal.SecondChoice.Point.X + "，" + proposal.SecondChoice.Point.Y + "）。";

        private void PreparePreviousGoal(ChatCommand command, Actor actor, ChatGoal prior, string action, string finish,
            int quantity, GoalIntent intent, bool nearest, string chosen, bool forbidWormhole, bool questFish = false, bool commit = false,
            int fishType = 0, bool? endWhenBlocked = null)
        {
            var run = command.Run;
            // Selecting a point fixes the reference. Permission still comes from the commission that opened the choice.
            bool shortChoice = run.Authority.BarePreviousOrdinal != null;
            var goal = new ChatGoal
            {
                Boundary = run.Boundary, MessageId = shortChoice ? run.Proposal.ChoiceMessageId : run.Id, Anchor = prior.Anchor, Subject = prior.Subject,
                RawEvidence = shortChoice ? run.Proposal.ChoiceSource : run.PlayerText, ForbidWormhole = forbidWormhole,
                Action = action, Finish = finish, Biome = prior.Biome, Liquid = prior.Liquid, Ore = prior.Ore, FromProposal = true, Quantity = quantity,
                Coast = prior.Coast, QuestFish = questFish, Permission = shortChoice ? new ChatAuthority(run.Proposal.ChoiceSource) : run.Authority,
                PlayerPermission = shortChoice ? run.Proposal.ChoicePermission : run.Semantics,
                RelativeTo = prior.RelativeTo, Reference = prior.Reference, Radius = prior.Radius,
                SearchPurpose = action == "fish" ? "fish" : prior.Purpose, SiteObservation = prior.SiteObservation,
                Nearest = nearest || prior.Nearest || run.Authority.RequestsNearestSurvey,
                ChosenSite = chosen,
                Progress = SurveyNotDeparted(prior)
            };
            if (action == "fish")
            {
                if (!TryResolveFishingEffect(goal.Permission, fishType, endWhenBlocked, out goal.FishType, out goal.FishingFinishCondition, out var denial,
                    goal.PlayerPermission))
                { RejectChatTool(command, denial, code: "fishing_effect"); return; }
                if (run.Authority.ForbidsFishing)
                { RejectChatTool(command, "玩家明确要求别钓鱼。", code: "fishing_effect"); return; }
            }
            if (!shortChoice && !AllowsSiteEffect(run, action, prior.Subject, prior.Biome, prior.Liquid,
                finish, quantity, prior.Radius, prior.RelativeTo, goal.FishType, reference: goal.Reference, purpose: goal.Purpose,
                finishWhen: goal.FishingFinishCondition))
            { RejectChatTool(command, ChatAuthority.Denied, code: "player_effect"); return; }
            if (prior.Liquid == null && prior.Ore < 0 && prior.SiteObservation.Completed == 1 &&
                prior.SiteObservation.Value is string named && ExactChatDestination(named, prior.Subject))
            {
                WorldMemory.Place saved = null;
                SharedWorldMemory?.TryGetPlace(named, out saved);
                string liquid = saved?.Category == "shimmer" ? "shimmer" : NamedChatLiquid(prior.Subject);
                int ore = saved?.Category == "ore" ? saved.OreTileType : TryChatSearchOre(prior.Subject, out int namedOre) ? namedOre : -1;
                if (action == "fish" && (liquid == "shimmer" || ore >= 0))
                { RejectChatTool(command, "刚才的地点没有可用于钓鱼的普通水域证据。队友还没出发。"); return; }
                if (liquid != null || ore >= 0)
                {
                    // A recognized name supplies a fixed clue. Its title and
                    // saved category say what to inspect, not what is still there.
                    int reach = 12;
                    if (!TrySiteCenterReference(actor, prior.Anchor, named, out var namedPoint))
                    { RejectChatTool(command, "刚才查到的地标已无法确认。队友还没出发。"); return; }
                    if (prior.Radius > 0)
                    {
                        if (!TrySiteSpec(actor, prior.Anchor, prior.Biome, null, prior.Purpose, prior.RelativeTo, prior.Reference,
                                prior.Radius, out var spec))
                        { RejectChatTool(command, ChatSiteRangeMiss(prior)); return; }
                        reach = Math.Min(reach, prior.Radius - (int)Math.Ceiling(Math.Sqrt(SiteDistance(spec.Center, namedPoint))));
                        if (reach <= 0) { RejectChatTool(command, "这个地点在范围边缘，请明确允许现场查看它的周边。队友还没出发。"); return; }
                    }
                    goal.Liquid = liquid;
                    goal.Ore = liquid != null ? -1 : ore;
                    goal.RelativeTo = "reference";
                    goal.Reference = named;
                    goal.Anchor = new FishingAnchor(prior.Anchor, named, namedPoint);
                    goal.Radius = reach;
                    goal.SiteObservation = null;
                }
            }
            run.Intent = intent;
            run.Goal = run.Conversation.PendingGoal = goal;
            if (shortChoice) ClearSiteChoice(run.Proposal);
            run.OnsiteRejection = null;
            Volatile.Write(ref run.OnsiteReady, 1);
            if (commit)
            {
                StartChatGoal(ForwardChatTool(command, "start_local_task", NoOperationArguments), actor);
                return;
            }
            ReplyToGoal(command, goal.Progress, official: true);
        }

        private void InterpretSurveyReturn(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var prior = CurrentChatGoal(run);
            if (!ChatFields(command.Call.Arguments, "intent") || !run.Authority.RequestsReturn ||
                run.Semantics?.Allows("move_to", new Dictionary<string, object> { ["destination"] = "owner" }) != true ||
                prior?.TaskId == null ||
                prior.TaskId == Guid.Empty || !ReturnTaskCurrent(actor, prior.TaskId))
            { RejectChatTool(command, "没有可按这条指示返回的在途任务。"); return; }
            var goal = new ChatGoal
            {
                Boundary = run.Boundary, MessageId = run.Id, Anchor = run.Anchor, Subject = prior.Subject, RawEvidence = run.PlayerText,
                ForbidWormhole = prior.ForbidWormhole || run.Authority.ForbidsWormhole,
                Permission = run.Authority, PlayerPermission = run.Semantics,
                Action = "return", RevisionTaskId = prior.TaskId, Progress = "仍在原任务中，返回尚未受理。"
            };
            run.Intent = GoalIntent.Return;
            run.Goal = run.Conversation.PendingGoal = goal;
            ReplyToGoal(command, goal.Progress, official: true);
        }

        private void BlockChatGoal(ChatCommand command, ChatGoal goal, string reason, string code = null)
        {
            goal.Progress = reason;
            if (code != null) RejectChatTool(command, reason, code: code);
            else CompleteChatQuery(command, reason, reason, error: true);
        }

        private bool ExactChatDestination(string reference, string name)
        {
            if (reference.StartsWith("memory:", StringComparison.Ordinal))
                return TryTaskMemoryDestination(reference, out _, out var saved, out _) && String.Equals(saved, name, StringComparison.OrdinalIgnoreCase);
            if (reference.StartsWith("marker:", StringComparison.Ordinal))
                return TaskMarkers()?.Any(marker => "marker:" + marker.Id == reference &&
                    String.Equals(marker.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
            if (reference.StartsWith("pylon:", StringComparison.Ordinal) && Main.PylonSystem?.Pylons != null)
                return Main.PylonSystem.Pylons.Any(pylon => PylonTaskReference(pylon) == reference &&
                    NamesChatPylon(pylon, name));
            return false;
        }

        private IEnumerable<string> ExactChatDestinations(string subject, FishingAnchor anchor)
        {
            if (TaskMarkers() is IReadOnlyList<MarkerRecord> markers)
                foreach (var marker in markers)
                    if (String.Equals(marker.Name, subject, StringComparison.OrdinalIgnoreCase)) yield return "marker:" + marker.Id;
            if (Main.PylonSystem?.Pylons != null)
                foreach (var pylon in Main.PylonSystem.Pylons)
                    if (NamesChatPylon(pylon, subject)) yield return PylonTaskReference(pylon);
            foreach (var saved in FindTaskMemoryDestinations(subject, anchor.Feet.ToTileCoordinates()))
                if (String.Equals(saved.Name, subject, StringComparison.OrdinalIgnoreCase)) yield return saved.Ref;
        }

        private static bool NamesChatPylon(TeleportPylonInfo pylon, string name)
        {
            string local = SiteBiomeName(NormalizeSiteBiome(pylon.TypeOfPylon.ToString()));
            return String.Equals(PylonTaskName(pylon), name, StringComparison.OrdinalIgnoreCase) ||
                local.Length != 0 && (name == local + "晶塔" || name == local + " 晶塔");
        }

        private bool CurrentPriorChatPlace(ChatGoal goal, out string name)
        {
            name = null;
            return goal.PriorPoint.HasValue && TryTaskMemoryDestination(goal.PriorPlace, out var point, out name, out _) &&
                point == goal.PriorPoint.Value;
        }

        // Canonical names corroborate familiar labels when the player used
        // one. Descriptive wording outside the game glossary remains semantic.
        private static bool CompatibleSitePurpose(string action, string purpose, bool locate) => purpose == null ||
            (locate ? purpose == "observe" || purpose == "stand" || purpose == "fish" :
                purpose == (action == "fish" ? "fish" : action == "survey" ? "observe" : "stand"));

        private static bool NamesBiome(string subject, (string Key, string Label, Func<Player, bool> Matches, string Alias) biome) =>
            NamesSite(subject, biome.Key) || NamesSite(subject, biome.Label) || biome.Alias?.Split('|').Any(alias => NamesSite(subject, alias)) == true;

        private bool NamesFieldStandbySite(string lead) => NamedChatLiquid(lead) != null || SiteBiomes.Any(biome => NamesBiome(lead, biome)) ||
            TaskMarkers()?.Any(marker => !String.IsNullOrWhiteSpace(marker.Name) && NamesSite(lead, marker.Name)) == true;

        private static string NamedChatLiquid(string subject) => NamedChatLiquids(subject).FirstOrDefault();

        private static IEnumerable<string> NamedChatLiquids(string subject)
        {
            bool shimmer = NamesSite(subject, "微光") || NamesSite(subject, "shimmer");
            bool honey = NamesSite(subject, "蜂蜜") || NamesSite(subject, "honey");
            bool lava = NamesSite(subject, "熔岩") || NamesSite(subject, "岩浆") || NamesSite(subject, "lava");
            if (shimmer) yield return "shimmer";
            if (honey) yield return "honey";
            if (lava) yield return "lava";
            if (NamesSite(subject, "普通水") || !shimmer && !honey && !lava &&
                (NamesSite(subject, "水面") || NamesSite(subject, "水池") || NamesSite(subject, "water")))
                yield return "water";
        }

        private static bool MatchesExplicitSite(string subject, string biome, string liquid, bool fish)
        {
            var explicitBiomes = SiteBiomes.Where(row => row.Key != "shimmer" && NamesBiome(subject, row)).ToArray();
            if (explicitBiomes.Length > 0 && !explicitBiomes.Any(row => row.Key == biome)) return false;
            string named = NamedChatLiquid(subject);
            return named == null || liquid == named || named == "shimmer" && biome == "shimmer" || named == "water" && liquid == null && fish;
        }

        private static bool NamesSite(string text, string name) => !String.IsNullOrEmpty(text) && (name.Any(c => c > 127) ? text.Contains(name) :
            Regex.IsMatch(text, @"\b" + Regex.Escape(name) + @"\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase));

        private static string ExplicitSiteOrigin(string text)
        {
            if (text.Contains("离我") || text.Contains("我刚才那") || text.Contains("我脚边") || text.Contains("我脚下") ||
                text.StartsWith("这里", StringComparison.Ordinal) || text.StartsWith("这儿", StringComparison.Ordinal) ||
                text.Contains("在这里") || text.Contains("在这儿") ||
                NamesSite(text,"near me") || NamesSite(text,"closest to me") || NamesSite(text,"my previous spot")) return "here";
            if (text.Contains("离你") || text.Contains("你脚边") || text.Contains("你脚下") ||
                NamesSite(text,"closest to you") || NamesSite(text,"near you")) return "companion";
            return null;
        }

        // The accepted task owns the body-side action lease. A previous chat
        // receipt alone cannot renew cancelled or displaced native work.
        private bool RevisionTaskCurrent(Actor actor, Guid taskId)
        {
            if (taskId == Guid.Empty) return true;
            if (actor.TaskWork != null) return actor.TaskWork.Id == taskId && actor.TaskWork.Active;
            return actor.TaskControlId == taskId && actor.Fishing?.OwnerTaskId == taskId &&
                taskLedger.TryGetValue(taskId, out var job) && job.State == "succeeded";
        }

        private bool ReturnTaskCurrent(Actor actor, Guid taskId) => taskId != Guid.Empty &&
            (RevisionTaskCurrent(actor, taskId) || actor.TaskWork == null &&
                taskLatest.TryGetValue((actor.Profile.OwnerId, actor.Profile.Id), out Guid latest) && latest == taskId &&
                taskLedger.TryGetValue(taskId, out var prior) && prior.State == "succeeded" && prior.SurveyPoint.HasValue);

        private bool WithinChatSiteRange(Actor actor, ChatGoal goal, string site) => goal.Radius == 0 ||
            TryChatSiteWithinRange(actor, goal, site, out _);

        private bool TryChatSiteWithinRange(Actor actor, ChatGoal goal, string site, out Point point)
        {
            point = default;
            return TrySiteSpec(actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo, goal.Reference, goal.Radius, out var spec) &&
                TrySiteCenterReference(actor, goal.Anchor, site, out point) && SiteDistance(spec.Center, point) <= (long)goal.Radius * goal.Radius;
        }

        private static string ChatSiteRangeMiss(ChatGoal goal) => "还没有在指定的 " + goal.Radius + " 格内核实到这个地点。";

        private string RetainedGoalSiteEvidence(CompanionTaskOutcome found, Actor actor)
        {
            // Observation details can quote the original textual selector.
            // A freshly verified site witness is an opaque native reference.
            string summary = "地点查验：" + found.State + "，找到 " + found.Completed + " 处。";
            return TryResolveSite(found.Value, actor, out _) ? summary + "\n地点凭据：" + found.Value : summary;
        }

        private CompanionTaskOutcome QueryChatGoalSite(ChatRun run, ChatGoal goal, Actor actor)
        {
            if (goal.ChosenSite != null)
            {
                if (!TryResolveSite(goal.ChosenSite, actor, out var chosen) || !ActualSiteResource(chosen.Candidate.Point, chosen.Spec, false))
                    return TaskOutcome("failed", "选定地点的资源已变化或无法核实。");
                var point = chosen.Candidate.Point;
                return TaskOutcome("succeeded", "当前选定的地点在图格（" + point.X + "，" + point.Y + "），实际落脚还需现场核实。", 1, goal.ChosenSite);
            }
            if (goal.Coast != null)
                return TaskOutcome("succeeded", (goal.Coast == "left_ocean" ? "左海岸" : "右海岸") + "是本次指定区域，仍需到场核实原版钓位。", 0);
            if (goal.PriorPlace != null)
            {
                if (!CurrentPriorChatPlace(goal, out string name)) return TaskOutcome("failed", "发话时记录的微光池已无法确认。");
                if (!WithinChatSiteRange(actor, goal, goal.PriorPlace)) return TaskOutcome("failed", ChatSiteRangeMiss(goal));
                return TaskOutcome("succeeded", "找到发话时记录的微光池「" + name + "」。", 1, goal.PriorPlace);
            }
            if (goal.Biome == null && goal.Liquid == null && goal.Ore < 0)
            {
                var named = ExactChatDestinations(goal.Subject, goal.Anchor).Distinct();
                if (goal.Nearest && TrySiteSpec(actor, goal.Anchor, null, null, goal.Purpose == "fish" ? "stand" : goal.Purpose,
                    goal.RelativeTo, goal.Reference, goal.Radius, out var spec))
                {
                    var closest = new List<(string Reference, Point Point, long Distance)>();
                    foreach (string reference in named)
                        if (TrySiteCenterReference(actor, goal.Anchor, reference, out var point) &&
                            (goal.Radius == 0 || SiteDistance(spec.Center, point) <= (long)goal.Radius * goal.Radius))
                            closest.Add((reference, point, SiteDistance(spec.Center, point)));
                    var sorted = closest.OrderBy(site => site.Distance).Take(2).ToArray();
                    if (sorted.Length > 0 && (sorted.Length == 1 || sorted[0].Distance < sorted[1].Distance))
                    {
                        string observer = spec.Around == "companion" ? "队友" : spec.Around == "here" ? "发话时玩家位置" : "指定参照点";
                        return TaskOutcome("succeeded", "最近的同名地点「" + goal.Subject + "」位于图格（" + sorted[0].Point.X + "，" + sorted[0].Point.Y +
                            "），距" + observer + "约 " + (int)Math.Sqrt(sorted[0].Distance) + " 格。尚需确认现场可用。", 1, sorted[0].Reference);
                    }
                }
                var exact = named.Where(site => WithinChatSiteRange(actor, goal, site)).Take(2).ToArray();
                if (exact.Length == 1) return TaskOutcome("succeeded", "找到当前世界的地点「" + goal.Subject + "」。", 1, exact[0]);
                if (goal.Radius > 0) return TaskOutcome("failed", exact.Length == 0 ? ChatSiteRangeMiss(goal) : "指定范围内有同名地点，需要先核对具体位置。");
                return ReadChatTaskObservation(TaskIdentity(run.Boundary), "observe_destinations",
                    new Dictionary<string, object> { ["filter"] = goal.Subject }, goal.Anchor);
            }
            return ReadChatTaskObservation(TaskIdentity(run.Boundary), "query_sites", ChatSiteSelectors(goal), goal.Anchor);

        }

        private static void AddFishingEffect(ChatGoal goal, IDictionary<string, object> args)
        {
            if (goal.Quantity > 0) args["quantity"] = goal.Quantity;
            if (goal.FishType > 0) args["item_type"] = goal.FishType;
            if (goal.EndFishingWhenBlocked)
            {
                args["finish_if_blocked"] = true;
                args["finish_when"] = goal.FishingFinishCondition;
            }
        }

        private static Dictionary<string, object> ChatSiteSelectors(ChatGoal goal)
        {
            var args = new Dictionary<string, object>
            {
                ["purpose"] = goal.Purpose, ["relative_to"] = goal.RelativeTo
            };
            if (goal.Biome != null) args["biome"] = goal.Biome;
            if (goal.Liquid != null) args["liquid"] = goal.Liquid;
            if (goal.Ore >= 0) args["ore_type"] = goal.Ore;
            if (goal.Reference != null) args["reference"] = goal.Reference;
            if (goal.Radius > 0) args["radius"] = goal.Radius;
            return args;
        }

        private static string SiteChatProgress(ChatGoal goal, CompanionTaskOutcome found)
        {
            string summary = goal.Biome == null && goal.Liquid == null && goal.Ore < 0 ? PlayerChatFact(found.Detail) :
                SiteChatSummary(found, locations: goal.Action == "observe");
            if (goal.Action == "observe" || goal.TaskId != Guid.Empty) return summary;
            return summary.TrimEnd('。') + "。队友还没出发。";
        }

        private string ChatCapabilityOverview()
        {
            var registered = new HashSet<string>(GetTaskCapabilities().Select(tool => tool.Name), StringComparer.Ordinal);
            var categories = new List<string>();
            if (registered.Contains("move_to")) categories.Add("找地点、走到指定位置、跟随或等候");
            if (registered.Contains("fish_at")) categories.Add("有鱼竿、鱼饵和合适钓位时钓鱼");
            if (registered.Contains("mine_area")) categories.Add("按指定矿种和范围开采");
            if (registered.Contains("clear_area")) categories.Add("按指定范围清理可攻击目标");
            if (registered.Contains("craft_item")) categories.Add("检查材料和工作站后制作物品");
            return "我能查看现场、装备和背包，也能" + String.Join("，", categories) + "。具体行动以当前世界和可用物品为准。" +
                "\n用 find_game 的 kind=tool 查询背包、配方、存档或玩法，operation 依次为 query_inventory、get_game_item_sources、find_world_memory、find_game_skills。" +
                "\n用 find_game 的 kind=details 加 operation 查参数。完整清单用 kind=tool、operation=list_capabilities。";
        }

        private static ChatCommand ForwardChatTool(ChatCommand command, string operation, IReadOnlyDictionary<string, object> args) =>
            new ChatCommand
            {
                Run = command.Run, Call = new LlmToolCall(command.Call.Id, operation, "{}", args),
                Cancellation = command.Cancellation, Reply = command.Reply, Operation = command.Operation
            };

        private ChatGoal CurrentChatGoal(ChatRun run)
        {
            var accepted = run.Conversation.Goal;
            var pending = run.Conversation.PendingGoal;
            if (accepted != null && SameModelGoal(accepted.Boundary, run.Boundary)) return accepted;
            return pending != null && SameModelGoal(pending.Boundary, run.Boundary) ? pending : null;
        }

        private string ExplainChatGoal(ChatRun run, ChatGoal goal)
        {
            if (goal.TaskId != Guid.Empty)
            {
                var task = CurrentGoalTask(run.Conversation, GetTask(run.Boundary.Owner, run.Boundary.Profile, goal.TaskId));
                return FormatTaskPublic(task, !goal.HistoryTextRetired && ModelTaskTextCurrent(run, task));
            }
            if (goal.HistoryTextRetired || !SameModelGoal(goal.Boundary, run.Boundary))
                return goal.Cancelled ? "此前的委托未受理。" : "还有一项尚未受理的委托，队友没有出发。";
            return goal.Action == "observe" || goal.Progress.Contains("没出发") || goal.Progress.Contains("未受理") || goal.Cancelled ? goal.Progress :
                goal.Progress.TrimEnd('。') + "。队友这次还没出发。";
        }

        private static void RememberStatusBasis(ChatRun run, CompanionTaskSnapshot task)
        {
            run.StatusTask = task.TaskId;
            run.StatusRevision = task.Revision;
            run.StatusState = task.State;
            run.StatusDetail = task.Detail;
        }

        private static void CancelUnstartedGoal(ChatSession chat, string progress)
        {
            if (chat.Proposal != null)
            {
                // Manual control retires the proposal's permission to depart while keeping its factual clue.
                chat.Proposal.DepartureDeclined = true;
                ClearSiteChoice(chat.Proposal);
            }
            if (chat.PendingGoal == null) return;
            chat.PendingGoal.Cancelled = true;
            chat.PendingGoal.Progress = progress;
        }

        private static void ClearSiteChoice(ChatSiteProposal proposal)
        {
            // A short ordinal only answers the adjacent question. The factual sites remain available.
            proposal.ChoiceAction = null;
            proposal.ChoiceFinish = null;
            proposal.ChoiceQuantity = 0;
            proposal.ChoiceMessageId = Guid.Empty;
            proposal.ChoiceSource = null;
            proposal.ChoiceForbidWormhole = false;
        }

        private static void ReplyToGoal(ChatCommand command, string text, bool official = false, bool repeated = false)
        {
            command.Reply.TrySetResult(new LlmToolResult(command.Call.Id, text,
                recoveryFact: official ? ShortChatFact(text) : null,
                repeated: repeated));
        }
    }
}
