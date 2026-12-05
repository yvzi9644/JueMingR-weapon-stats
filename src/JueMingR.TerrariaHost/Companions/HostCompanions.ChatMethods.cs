using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using JueMingR.Platform.Llm;
using JueMingR.Platform.Companions;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private const string GoalTravelModes = "{\"type\":\"string\",\"enum\":[\"auto\",\"required_pylon\",\"preferred_pylon\",\"forbidden_pylon\",\"walk\"]}";
        private const string GoalTravelFields = "\"mode\":" + GoalTravelModes + "," +
            "\"source_pylon\":{\"type\":\"string\"},\"destination_pylon\":{\"type\":\"string\"}";
        private const string GoalRevisionTravelField = "\"travel\":{\"type\":\"object\",\"additionalProperties\":false," +
            "\"properties\":{" + GoalTravelFields + "},\"required\":[\"mode\"]}";

        private static LlmToolDefinition GoalTravelTool => ChatTool("revise_goal_travel",
            "更新已受理目标的交通办法，保留同一 GoalId、阶段、地点、完成量、收尾和原生回执。" +
            "required_pylon 确实必须走晶塔；preferred_pylon 优先比较晶塔；forbidden_pylon 继续用其他合法路线；walk 只走陆路；auto 恢复自动。" +
            "source_pylon 和 destination_pylon 可省略以保留已有指定塔，缺省的塔由游戏选择。指定时先用 find_game 的 observe_travel 核实真实引用。" +
            "如果玩家只修改虫洞禁用状态，照填当前 mode，省略晶塔引用。" +
            "前台只改交通时用此工具。若同一句还需改后续要求，用 interpret_goal 的 revise 一并提交。后台使用已有许可与实时事实。",
            "\"goal_id\":{\"type\":\"string\"}," + GoalTravelFields,
            ",\"required\":[\"goal_id\",\"mode\"]");

        private static LlmToolDefinition GoalWormholeTool => ChatTool("recall_via_owner",
            "按玩家明确授权使用一次虫洞药水，队友传到玩家身边。独立召回省略 goal_id；" +
            "玩家明确要求先到他身边再继续当前委托时填原 GoalId，原委托条件和完成量保留。" +
            "玩家另要求结束旧工作才传 end_old_work=true。以原版消耗和抵达回执核对结果。",
            "\"goal_id\":{\"type\":\"string\"},\"end_old_work\":{\"type\":\"boolean\"}");

        private static bool TryGoalTravelMethod(string mode, out CompanionTravelMethod method)
        {
            switch (mode)
            {
                case "required_pylon": method = CompanionTravelMethod.RequirePylon; return true;
                case "preferred_pylon": method = CompanionTravelMethod.PreferPylon; return true;
                case "forbidden_pylon": method = CompanionTravelMethod.ForbidPylon; return true;
                case "walk": method = CompanionTravelMethod.Walk; return true;
                case "auto":
                case null: method = CompanionTravelMethod.Automatic; return true;
                default: method = default; return false;
            }
        }

        private void ObserveChatTravel(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            if (!ChatFields(command.Call.Arguments))
            { RejectChatTool(command, "交通观察不需要参数。"); return; }
            var goal = run.ResumeGoal ?? CurrentChatGoal(run);
            var fact = new List<string>();
            var lines = new List<string>
            {
                goal == null ? "当前没有已受理目标。" : "目标 " + goal.Id.ToString("N") + " / " + goal.Version +
                    "；当前方法 " + goal.TravelMethod + "；" + ExplainChatGoal(run, goal),
                "晶塔清单（按当前世界的身份登记。接驳和原版传送资格由实际路线与原版提交核实）："
            };
            if (goal != null && taskLedger.TryGetValue(goal.TaskId, out var current))
            {
                var last = current.Receipts.LastOrDefault();
                fact.Add(goal.Id.ToString("N") + ":" + goal.Version + ":" + current.Cursor + ":" + current.State +
                    ":" + last?.Reason + ":" + last?.AttemptId + ":" + last?.Completed);
                lines.Insert(1, "已指定出发塔：" + PylonAt(goal.SourcePylon) + "，到达塔：" + PylonAt(goal.DestinationPylon) +
                    (goal.ForbidWormhole ? "，当前目标禁止虫洞。" : "。"));
            }
            if (actor.TaskTravel is TaskTravel travel)
            {
                var navigator = actor.Behavior.Navigator;
                var route = navigator.ReadTaskProgress(travel.Feet);
                lines.Add("接驳：" + route.QueryStatus + "，等待：" + route.Waiting + "，阻碍：" + route.Scope +
                    "，候选晶塔边：" + navigator.PylonCandidates + "，原版晶塔抵达回执：" + navigator.PylonConfirmed);
                fact.Add(route.StageTarget.ToTileCoordinates() + ":" + route.QueryStatus + ":" + route.Waiting + ":" +
                    route.Scope + ":" + navigator.PylonCandidates + ":" + navigator.PylonConfirmed);
            }
            int turn = Volatile.Read(ref run.Progress)?.ModelTurns ?? 0;
            int count = 0;
            var pylons = Main.PylonSystem?.Pylons;
            if (pylons != null)
                foreach (var pylon in pylons)
                {
                    var point = new Point(pylon.PositionInTiles.X, pylon.PositionInTiles.Y);
                    string reference = PylonTaskReference(pylon);
                    count++;
                    // A fresh snapshot cannot erase already delivered evidence.
                    // Admission still checks the tower against live registration.
                    if (!run.ObservedPylons.ContainsKey(reference)) run.ObservedPylons.Add(reference, turn);
                    bool loaded = CompanionNativeContact.Loaded(point.X, point.Y);
                    fact.Add(reference + ":" + loaded);
                    lines.Add(PylonTaskName(pylon) + "，引用 " + reference + "，位置 " + point.X + "," + point.Y +
                        (loaded ? "，局部地形已加载" : "，局部地形待加载") +
                        (Vector2.DistanceSquared(actor.Body.Center, pylon.PositionInTiles.ToWorldCoordinates()) < 128f * 128f ? "，身体在附近" : ""));
                }
            if (count == 0) lines.Add("当前没有已登记晶塔。");
            CompleteCapabilityQuery(command, "travel-observation", String.Join("\n", lines),
                "已查看目标交通与登记的晶塔。", String.Join("\n", fact.OrderBy(row => row, StringComparer.Ordinal)));

            string PylonAt(Point? point)
            {
                if (!point.HasValue) return "未指定";
                var registered = Main.PylonSystem?.Pylons;
                if (registered != null)
                    foreach (var pylon in registered)
                        if (pylon.PositionInTiles.X == point.Value.X && pylon.PositionInTiles.Y == point.Value.Y)
                            return PylonTaskName(pylon);
                return "原指定塔当前未登记";
            }
        }

        private bool ResolveGoalPylon(ChatRun run, string reference, out Point? point)
        {
            point = null;
            if (reference == null) return true;
            if (!PylonReferenceDelivered(run, reference) || Main.PylonSystem?.Pylons == null) return false;
            foreach (var pylon in Main.PylonSystem.Pylons)
                if (PylonTaskReference(pylon) == reference)
                {
                    point = new Point(pylon.PositionInTiles.X, pylon.PositionInTiles.Y);
                    return true;
                }
            return false;
        }

        private bool ResolveNamedGoalPylon(ChatRun run, string name, string reference, out Point? point)
        {
            if (name == null) return ResolveGoalPylon(run, reference, out point);
            point = null;
            var pylons = Main.PylonSystem?.Pylons;
            if (pylons == null) return false;
            string matched = null;
            foreach (var pylon in pylons)
            {
                string id = PylonTaskReference(pylon);
                if (reference != null && id != reference) continue;
                if (!String.Equals(PylonTaskName(pylon), name, StringComparison.OrdinalIgnoreCase) &&
                    !PylonChineseName(pylon.TypeOfPylon).Split(' ').Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (point.HasValue) return false;
                point = new Point(pylon.PositionInTiles.X, pylon.PositionInTiles.Y);
                matched = id;
            }
            return matched != null && PylonReferenceDelivered(run, matched);
        }

        private static bool PylonReferenceDelivered(ChatRun run, string reference) =>
            run.ObservedPylons.TryGetValue(reference, out int observedAt) &&
            observedAt < (Volatile.Read(ref run.Progress)?.ModelTurns ?? 0);

        private static bool SealsTravelRevision(PlayerSemantics permission, ChatGoal goal) =>
            permission?.Act == "revise" && (permission.Travel.HasValue || permission.ClearSourcePylon ||
                permission.ClearDestinationPylon || permission.WormholePermission == "allow" ||
                permission.WormholePermission == "forbid" && !goal.ForbidWormhole);

        private readonly struct GoalLeg : IEquatable<GoalLeg>
        {
            private readonly (int Cursor, int Iteration, CompanionTaskStep Step, Guid Attempt, string Reference, Point? Destination) fact;

            internal GoalLeg(int cursor, int iteration, CompanionTaskStep step, Guid attempt, string reference, Point? destination)
                => fact = (cursor, iteration, step, attempt, reference, destination);

            public bool Equals(GoalLeg other) => fact.Equals(other.fact);
        }

        private static GoalLeg CurrentGoalLeg(TaskJob job)
        {
            if (job == null || job.Cursor >= job.Steps.Count) return default;
            var attempt = job.Current ?? job.RetiredExecution;
            if (attempt != null && (attempt.StepIndex != job.Cursor || attempt.Iteration != job.Iteration)) attempt = null;
            var arrival = attempt?.State as ArrivalSearch ?? (attempt?.State as SiteWork)?.Arrival ??
                (attempt?.State as TaskFish)?.Site;
            // Footing samples and temporary safety moves can change within
            // one leg. Bind to the actual destination, before choosing a stand.
            Point? destination = null;
            if (arrival != null && !arrival.OwnerTarget && arrival.Npc == null)
                destination = new Point(arrival.X, arrival.Y);
            else if (attempt?.State is WorldUse world) destination = world.Point;
            else if (attempt?.State is TaskExtraction extraction) destination = extraction.Target.Point;
            else if (attempt?.State is TaskChestTransfer transfer && transfer.Chest != null)
                destination = new Point(transfer.Chest.x, transfer.Chest.y);
            return new GoalLeg(job.Cursor, job.Iteration, job.Steps[job.Cursor], attempt?.AttemptId ?? Guid.Empty,
                arrival?.Reference, destination);
        }

        private string SealedGoalRevisionHint(ChatRun run)
        {
            var permission = run.Semantics;
            var chat = run.Conversation;
            var goal = chat.Goal;
            if (permission?.Act != "revise" || goal == null || goal.Id != run.GoalAtSend ||
                goal.Version != run.GoalVersionAtSend || goal.TaskId != run.GoalTaskAtSend ||
                chat.ControlEpoch != run.StartingControlEpoch || goal.PlanningPaused || !HasLiveGoal(chat) ||
                !taskLedger.TryGetValue(goal.TaskId, out var job) ||
                !actors.TryGetValue(run.Boundary.Profile, out var actor) || !SameTaskIdentity(job.Identity, TaskIdentity(run.Boundary)))
                return null;

            bool route = SealsTravelRevision(permission, goal);
            var pending = goal.Stages?.Skip(goal.NextStage + goal.AdmittedStages).ToArray();
            bool future = pending != null && pending.Length != 0;
            if (route && (!run.GoalLegAtSend.Equals(CurrentGoalLeg(job)) || job.Paused ||
                permission.Travel.HasValue && permission.Travel != goal.TravelMethod && TravelChangeUnavailable(actor, job) != null))
                return null;
            if (permission.Effects.Count != 0 && (!future || permission.Effects.Any(effect =>
                effect.Effect != "stand_by" && effect.Effect != "follow_owner"))) return null;
            bool named = permission.SourcePylonName != null || permission.DestinationPylonName != null;
            string guidance = goal.Id.ToString("N");
            if (route && named)
                guidance += (permission.SourcePylonName != null && permission.DestinationPylonName != null ?
                    "。本条消息已封存两座指定晶塔。" : "。本条消息已封存一座指定晶塔。") +
                    "先用 find_game 的 kind=observe、operation=observe_travel 核实，再使用已核实的 source_pylon 和 destination_pylon";
            if (route && permission.Effects.Count == 0)
                return "当前目标 " + guidance + "。用 revise_goal_travel 更新原目标。";
            if (!future) return null;
            return "当前目标 " + guidance + "。使用 interpret_goal，intent=revise 和同一 goal_id" +
                (route ? "，须在同一次提案提供 travel 和 requirements" : "，在 requirements 中给要改的阶段") +
                "。尚未受理的要求 ID：" + String.Join("、", pending.Select(stage => stage.Id)) + "。";
        }

        private sealed class GoalTravelProposal
        {
            internal CompanionTravelMethod Method;
            internal string Source, Destination;
        }

        private sealed class GoalRouteRevision
        {
            internal CompanionTravelMethod Method;
            internal Point? Source, Destination;
            internal bool ForbidWormhole, ChangesMethod, ChangesRestriction;
            internal bool Changed => ChangesMethod || ChangesRestriction;
            internal GoalRouteRestart Restart;
        }

        private sealed class GoalRouteRestart
        {
            internal IReadOnlyList<CompanionTaskStep> Steps;
            internal int Offset;
            internal IReadOnlyList<int?> OutputSlots;
            internal IReadOnlyDictionary<int, CompanionTaskAttempt> PriorReceipts;
            internal CompanionTaskAttempt PriorAdjacent;
            internal HashSet<string> FixedSites;
        }

        private static bool TryReadGoalTravelProposal(IReadOnlyDictionary<string, object> args, out GoalTravelProposal proposal)
        {
            proposal = null;
            if (!ChatString(args, "mode", 24, out var mode) || mode == null || !TryGoalTravelMethod(mode, out var method) ||
                !ChatString(args, "source_pylon", 64, out var source) || !ChatString(args, "destination_pylon", 64, out var destination))
                return false;
            proposal = new GoalTravelProposal { Method = method, Source = source, Destination = destination };
            return true;
        }

        private void ReviseGoalTravel(ChatCommand command, Actor actor)
        {
            if (ReplyToRepeatedGoalRevision(command)) return;
            var args = command.Call.Arguments;
            if (!ChatFields(args, "goal_id", "mode", "source_pylon", "destination_pylon") ||
                !ChatString(args, "goal_id", 36, out var id) || !TryReadGoalTravelProposal(args, out var proposal))
            { RejectChatTool(command, "请提供当前目标编号和交通方法。"); return; }
            ReviseGoalTransaction(command, actor, id, proposal, null, null);
        }

        private bool ReplyToRepeatedGoalRevision(ChatCommand command)
        {
            var run = command.Run;
            if (run.AcceptedEffect == 0) return false;
            if (run.AcceptedGoalRevision == ObservationEvidence(command.Call.Name, command.Call.Arguments))
                ReplyToGoal(command, run.GoalRevisionReceipt + "\n" + ExplainChatGoal(run, run.Goal), official: true, repeated: true);
            else RejectRepeatedChatWrite(command);
            return true;
        }

        private void ReviseGoalTransaction(ChatCommand command, Actor actor, string id, GoalTravelProposal proposal,
            IReadOnlyList<GoalRequirement> requirements, bool? declaredForbid)
        {
            var run = command.Run;
            var chat = run.Conversation;
            var goal = chat.Goal;
            var permission = run.Semantics;
            if (!Guid.TryParse(id, out var target) || goal == null || goal.Id != target ||
                !SameGoalWorld(goal.Boundary, run.Boundary) || !HasLiveGoal(chat) || goal.AwaitingBody || goal.PlanningPaused ||
                run.StartingControlEpoch != chat.ControlEpoch ||
                (run.ResumeGoal == null ? permission?.Act != "revise" || run.GoalAtSend != goal.Id || run.GoalVersionAtSend != goal.Version :
                    requirements != null || !GoalPlanCurrent(run)) ||
                !taskLedger.TryGetValue(goal.TaskId, out var job) || !SameTaskIdentity(job.Identity, TaskIdentity(run.Boundary)) ||
                run.ResumeGoal == null && (run.GoalTaskAtSend != job.Id ||
                    proposal != null && !run.GoalLegAtSend.Equals(CurrentGoalLeg(job))))
            {
                RejectChatTool(command, "当前目标、阶段或身体控制已变化，原有任务继续。请先查询当前进度。", code: "goal_stale");
                return;
            }
            if (run.ResumeGoal == null && (SealsTravelRevision(permission, goal) && proposal == null ||
                permission.Effects.Count != 0 && requirements == null))
            {
                RejectChatTool(command, "本条改令须一并提交已明确修改的交通和后续要求。原有任务继续。", code: "mixed_goal_revision");
                return;
            }
            if (job.Paused || actor.TaskWork != null && actor.TaskWork != job)
            {
                RejectChatTool(command, "当前已受理工作暂不能改法。\n" + FormatTaskForChat(chat, job.View), code: "goal_waiting");
                return;
            }

            if (!TryPrepareGoalRoute(run, actor, goal, job, proposal, out var route, out var denial, out var code))
            {
                RejectChatTool(command, denial, code: code, publicReason: code == "travel_reference"
                    ? "尚未核实这趟可用的指定晶塔，原有任务继续。" : PlayerChatFact(denial));
                return;
            }
            FutureRequirementsRevision future = null;
            if (requirements != null && !TryPrepareFutureRequirements(run, goal, requirements, out future, out denial))
            { RejectChatTool(command, denial); return; }
            if (declaredForbid == true && !route.ForbidWormhole)
            { RejectChatTool(command, "当前改令没有这一虫洞限制。原有任务继续。"); return; }
            if (route.ForbidWormhole && (job.Active && job.Steps.Skip(job.Cursor).Any(WormholeStep) ||
                route.Restart?.Steps.Any(WormholeStep) == true ||
                (future?.Stages ?? goal.Stages)?.Skip(goal.NextStage + goal.AdmittedStages)
                    .SelectMany(stage => stage.Options).SelectMany(option => option).Any(WormholeStep) == true))
            { RejectChatTool(command, "尚未执行的要求仍有虫洞操作。请明确修改相应要求。"); return; }
            if (future?.Changed == true && OverlapsUnsettledResource(job, future.ChangedEffects))
            { RejectChatTool(command, "上一项相同操作还在等待原版回执，原有任务继续。", code: "goal_waiting"); return; }
            if (!route.Changed && future?.Changed != true)
            {
                if (requirements == null)
                    ReplyToGoal(command, "当前目标已采用该交通方案。\n" + FormatTaskForChat(chat, job.View), repeated: true);
                else RejectChatTool(command, "方案没有改变已登记的后续要求；原有任务继续。");
                return;
            }

            // No live state is changed by either preflight. A replacement
            // installs the same goal and its receipts before the first publish.
            string receipt = (route.Changed ? "已受理当前目标的交通改法。原版使用与抵达将按实际回执更新。" : "") +
                (future?.Changed == true ? "已更新后续要求「" + String.Join("、", future.Ids) + "」。" : "");
            string fingerprint = ObservationEvidence(command.Call.Name, command.Call.Arguments);
            CompanionTaskSnapshot snapshot;
            if (route.Restart is GoalRouteRestart restart)
            {
                var accounting = NativeAccountingOrdinals(goal, ProjectRemainderAccounting(goal, job, restart.Steps, restart.OutputSlots));
                snapshot = SubmitGoalTaskCore(TaskIdentity(run.Boundary), goal.HistoryTextRetired ? "原委托续办" : job.Title,
                    restart.Steps, job.StepAnchors[job.Cursor], Guid.NewGuid(), goal.Id, route.ForbidWormhole,
                    job.Cursor == 0 ? job.ExactFirstItem : null,
                    restart.PriorAdjacent, restart.Offset, restart.PriorReceipts, run.ProcessId, run.HistoryEpoch,
                    job.RequireWorldSpawn, job.PreferObservedShore, route.Method, route.Source, route.Destination,
                    restart.OutputSlots, replacement =>
                    {
                        replacement.FixedSiteReferences = restart.FixedSites;
                        replacement.AccountingEffects = accounting;
                        CarryGoalFishingProgress(job, replacement.Id);
                        var navigator = actor.Behavior.Navigator;
                        if (navigator.HasTaskPylonReceipt(job.Id, route.Source, route.Destination))
                            navigator.CarryPylonReceipt(job.Id, replacement.Id);
                        goal.PreviousTasks.Add(job.Id);
                        goal.TaskId = replacement.Id;
                        goal.Progress = replacement.Detail;
                        goal.PlanningProblem = null;
                        goal.PlanPending = false;
                        Install(replacement);
                        MarkChatEffectAccepted(run);
                    });
                if (snapshot.TaskId == Guid.Empty)
                { RejectChatTool(command, FormatTaskPublic(snapshot)); return; }
                goal.Progress = FormatTaskPublic(snapshot);
            }
            else
            {
                Install(job);
                if (route.ChangesMethod) ApplyTaskTravelMethod(actor, job);
                MarkChatEffectAccepted(run);
                PublishTask(job, false);
                snapshot = job.View;
            }
            AddChatEntry(chat, "action", receipt, recover: true,
                presentation: LlmHistoryPresentation.Result, processId: run.ProcessId);
            ReplyToGoal(command, receipt + "\n" + FormatTaskForChat(chat, snapshot), official: true);

            void Install(TaskJob installed)
            {
                goal.TravelMethod = installed.TravelMethod = route.Method;
                goal.SourcePylon = installed.SourcePylon = route.Source;
                goal.DestinationPylon = installed.DestinationPylon = route.Destination;
                goal.ForbidWormhole = installed.ForbidWormhole = route.ForbidWormhole;
                if (future?.Changed == true)
                {
                    goal.Stages = future.Stages;
                    goal.PlanPending = true;
                }
                ++goal.Version;
                ++chat.ControlEpoch;
                if (run.ResumeGoal == null)
                {
                    goal.PlanOrigins.Add((run.Id, run.PlayerText));
                    goal.DiagnosticPlanningCount = 0;
                }
                run.RevisedGoal = true;
                run.Intent = GoalIntent.Revise;
                run.Goal = goal;
                run.AcceptedGoalRevision = fingerprint;
                run.GoalRevisionReceipt = receipt;
            }
        }

        private bool TryPrepareGoalRoute(ChatRun run, Actor actor, ChatGoal goal, TaskJob job, GoalTravelProposal proposed,
            out GoalRouteRevision route, out string denial, out string code)
        {
            route = new GoalRouteRevision { Method = goal.TravelMethod, Source = goal.SourcePylon,
                Destination = goal.DestinationPylon, ForbidWormhole = goal.ForbidWormhole };
            denial = null;
            code = "tool_rejected";
            if (proposed == null) return true;

            var permission = run.Semantics;
            string wormhole = permission?.WormholePermission;
            bool clearsPylon = permission?.ClearSourcePylon == true || permission?.ClearDestinationPylon == true;
            bool restrictionOnly = run.ResumeGoal == null && wormhole != null && permission.Travel == null &&
                !clearsPylon && proposed.Method == goal.TravelMethod && proposed.Source == null && proposed.Destination == null;
            bool fixedTravel = goal.TravelMethod == CompanionTravelMethod.RequirePylon ||
                goal.TravelMethod == CompanionTravelMethod.ForbidPylon || goal.TravelMethod == CompanionTravelMethod.Walk;
            bool authorized = run.ResumeGoal == null ? permission.Travel == proposed.Method || restrictionOnly ||
                clearsPylon && permission.Travel == null && proposed.Method == goal.TravelMethod : !fixedTravel ||
                goal.TravelMethod == proposed.Method && proposed.Source == null && proposed.Destination == null;
            if (!authorized)
            { denial = "这项改法超出该目标现有的交通许可。原有任务继续。"; return false; }
            bool usingPylon = proposed.Method == CompanionTravelMethod.RequirePylon || proposed.Method == CompanionTravelMethod.PreferPylon;
            if ((!usingPylon && (proposed.Source != null || proposed.Destination != null)) ||
                permission?.ClearSourcePylon == true && proposed.Source != null ||
                permission?.ClearDestinationPylon == true && proposed.Destination != null ||
                !ResolveNamedGoalPylon(run, permission?.SourcePylonName, proposed.Source, out var from) ||
                !ResolveNamedGoalPylon(run, permission?.DestinationPylonName, proposed.Destination, out var to))
            { denial = "该晶塔引用尚未由本轮现场观察核实，或已经失效。请先查 observe_travel；原有任务继续。"; code = "travel_reference"; return false; }
            if (goal.SourcePylon.HasValue && from.HasValue && from != goal.SourcePylon && permission?.SourcePylonName == null ||
                goal.DestinationPylon.HasValue && to.HasValue && to != goal.DestinationPylon && permission?.DestinationPylonName == null)
            { denial = "须保留还未撤回的出发或到达晶塔。原有任务继续。"; code = "travel_restriction"; return false; }
            route.Method = proposed.Method;
            route.Source = permission?.ClearSourcePylon == true ? null : from ?? goal.SourcePylon;
            route.Destination = permission?.ClearDestinationPylon == true ? null : to ?? goal.DestinationPylon;
            route.ForbidWormhole = wormhole == null ? goal.ForbidWormhole : wormhole == "forbid" || run.Authority.ForbidsWormhole;
            if (route.Source.HasValue && route.Source == route.Destination)
            { denial = "出发与抵达不能使用同一座晶塔。请先核实指定的晶塔。"; code = "travel_reference"; return false; }
            route.ChangesRestriction = route.ForbidWormhole != goal.ForbidWormhole;
            route.ChangesMethod = route.Method != goal.TravelMethod || route.Source != goal.SourcePylon || route.Destination != goal.DestinationPylon;
            if (!route.Changed) return true;
            if (job.GoalWormholePending || route.ChangesMethod && HasUnsettledResource(job))
            { denial = "当前原版操作还在结算，原有任务继续。"; code = "goal_waiting"; return false; }
            if (!route.ChangesMethod) return true;
            string unavailable = TravelChangeUnavailable(actor, job);
            if (unavailable != null)
            { denial = unavailable + "\n" + FormatTaskForChat(run.Conversation, job.View); code = "travel_finished"; return false; }
            var navigator = actor.Behavior.Navigator;
            if (navigator.HasTaskPylonPending(job.Id, actor.Mobility))
            {
                denial = "当前原版晶塔传送还在结算，原有任务继续。";
                code = "goal_waiting";
                return false;
            }
            bool constrainsPylons = route.Method == CompanionTravelMethod.RequirePylon || usingPylon &&
                (route.Source.HasValue || route.Destination.HasValue);
            if (constrainsPylons && navigator.HasTaskPylonReceipt(job.Id, null, null) &&
                !navigator.HasTaskPylonReceipt(job.Id, route.Source, route.Destination))
            {
                denial = "当前路段已完成一次原版晶塔传送，原来的抵达记录与后续接驳继续。";
                code = "travel_finished";
                return false;
            }
            if (!job.Active && !TryPrepareExhaustedRoute(run, actor, goal, job, out route.Restart))
            { denial = "当前未留下可以继续的路线与作业条件。\n" + FormatTaskForChat(run.Conversation, job.View); return false; }
            return true;
        }

        private bool TryPrepareExhaustedRoute(ChatRun run, Actor actor, ChatGoal goal, TaskJob job, out GoalRouteRestart restart)
        {
            restart = null;
            if (!BlocksGoal(job) || HasFutureStage(goal, job)) return false;
            var remaining = RemainingGoalPlan(job, goal);
            if (remaining == null || remaining.Count == 0 || !CanChangeTravel(remaining[0]) ||
                !ValidateTaskSteps(remaining, 0, out _)) return false;

            var priorReceipts = GoalOutputSlots(job, job.Cursor);
            var priorAdjacent = PreviousGoalReceipt(job, job.Cursor);
            var outputSlots = job.GoalOutputMap == null ? null : MapRemainingGoalOutputs(goal, job, remaining, remaining);
            int offset = job.GoalStepOffset + job.Cursor;
            if ((job.GoalOutputMap != null && outputSlots == null) ||
                !ReferencesEarlierGoalSteps(remaining, offset, outputSlots, priorReceipts, UsableGoalOutput(priorAdjacent))) return false;
            var fixedSites = FixedGoalSiteReferences(goal, remaining);
            if (fixedSites != null && fixedSites.Any(site => !HasCurrentFixedSite(actor, site))) return false;
            if (!TaskActor(TaskIdentity(run.Boundary), out var current) || current != actor) return false;
            restart = new GoalRouteRestart { Steps = remaining, Offset = offset, OutputSlots = outputSlots,
                PriorReceipts = priorReceipts, PriorAdjacent = priorAdjacent, FixedSites = fixedSites };
            return true;
        }

        private bool CanChangeTravel(CompanionTaskStep step) =>
            taskOperations.TryGetValue(step.Operation, out var operation) && operation.SeeksTravel && !IsGoalObservation(step) &&
            (step.Operation != "use_furniture" || StepText(step.Arguments, "action") != "stand") &&
            (step.Operation != "transfer_item" || TaskStepInputs(step).OfType<string>().Any(source =>
                source.StartsWith("chest:", StringComparison.Ordinal) || IsStepReference(source)));

        private string TravelChangeUnavailable(Actor actor, TaskJob job)
        {
            if (OwnsContinuousFishing(actor, job.Id) || actor.Fishing?.OwnerTaskId == job.Id)
                return "队友已经开始这个目标的钓鱼，仍会按原委托继续。";
            if (actor.TaskWork == job && actor.TaskControlId == job.Id && actor.TaskTravel is TaskTravel travel)
            {
                if (travel.Arrived || travel.LocalHold || job.Current?.WorksiteReached == true)
                    return "队友已到达本阶段的作业地点，原作业继续。";
                return null;
            }
            if (job.Current?.WorksiteReached == true || job.Current?.Issued == true)
                return "队友正在现场操作，原作业继续。";
            // A native work phase that is still finding a stand can accept
            // method constraints before it publishes its next TaskTravel.
            return job.Cursor < job.Steps.Count && CanChangeTravel(job.Steps[job.Cursor]) ? null :
                "当前阶段没有待换的交通路段。";
        }

        private void RecallGoalThroughOwner(ChatCommand command, Actor actor)
        {
            var run = command.Run;
            var chat = run.Conversation;
            var args = command.Call.Arguments;
            if (!ChatFields(args, "goal_id", "end_old_work") || !ChatString(args, "goal_id", 36, out var id) ||
                !ChatBool(args, "end_old_work", out var end) || id != null && end == true || run.ResumeGoal != null ||
                (id == null ? run.Semantics?.Act != "commission" : run.Semantics?.Act != "revise") ||
                run.Semantics.Effects.Count != (end == true ? 2 : 1) ||
                run.Semantics.Effects[0].Effect != "recall_to_owner" || !run.Semantics.Allows("recall_to_owner", args) ||
                end == true && !run.Semantics.Allows("stop_activity", NoOperationArguments))
            { RejectChatTool(command, ChatAuthority.Denied); return; }

            string dedup = "chat_wormhole:" + (id ?? "") + ":" + (end == true);
            if (run.Consumed.TryGetValue(dedup, out var admitted))
            {
                command.Reply.TrySetResult(new LlmToolResult(command.Call.Id, admitted.Output(), admitted.IsError,
                    recoveryFact: admitted.Label(), repeated: true));
                return;
            }
            var goal = chat.Goal;
            TaskJob job = null;
            if (id != null && (!Guid.TryParse(id, out var target) || goal == null || target != goal.Id ||
                !HasLiveGoal(chat) || goal.ForbidWormhole && run.Semantics.WormholePermission != "allow" ||
                run.Semantics.WormholePermission == "forbid" || goal.PlanningPaused || run.GoalAtSend != goal.Id ||
                run.GoalVersionAtSend != goal.Version || chat.ControlEpoch != run.StartingControlEpoch ||
                !taskLedger.TryGetValue(goal.TaskId, out job) || actor.Generation != job.Identity.Activation))
            { RejectChatTool(command, "目标、虫洞许可或上次原版结算已变化。原有任务继续。"); return; }
            if (job?.GoalWormholePending == true)
            { RejectChatTool(command, "同一目标已有一项虫洞传送未获最终回执。", repeated: true); return; }
            if (job != null && HasUnsettledResource(job))
            { RejectChatTool(command, "当前已提交的原版操作仍在结算，原作业继续。", code: "goal_waiting"); return; }
            var step = new CompanionTaskStep("recall_to_owner", NoOperationArguments);
            var steps = new[] { step };
            if (id == null && run.SubmittedPlans.ContainsKey(PlanFingerprint(steps)))
            {
                SubmitChatTask(command, TaskIdentity(run.Boundary), "召回队友", steps);
                return;
            }
            if (!run.Authority.Plan(steps, out var cost, player: run.Semantics))
            { RejectChatTool(command, cost.Denial); return; }
            if (!QueryManualRecall(actor.Profile.Id, out var failure))
            { RejectChatTool(command, failure); return; }
            if (job == null && end != true && !HasLiveGoal(chat) && actor.Fishing == null)
            {
                // A free-body one-off remains an ordinary native task.
                // The existing Task attempt owns late water/movement echoes.
                SubmitChatTask(command, TaskIdentity(run.Boundary), "召回队友", steps);
                return;
            }
            var card = NewChatAction(command, job == null ? "召回队友" : "当前目标经虫洞到玩家处", dedup, markAccepted: false);
            if (card == null) return;
            card.TaskId = job?.Id.ToString("N");
            if (job != null) job.GoalWormholePending = true;
            bool issued = TryRecall(actor.Profile.Id, automatic: false, chatResult: (state, message, pendingLateResult) =>
            {
                bool stillAwaiting = state == "running" || pendingLateResult;
                if (job != null) job.GoalWormholePending = stillAwaiting;
                // Single-player confirmation can run inside TryRecall.
                // Publish actual admission before the awaiting provider round
                // can mistake this synchronous receipt for an unhandled order.
                if (state == "succeeded" || state == "running" || state == "unconfirmed")
                    MarkChatEffectAccepted(run);
                if (state == "succeeded" && end == true && chat.ControlEpoch == run.StartingControlEpoch &&
                    chat.Goal == goal && ChatIdentityCurrent(run))
                {
                    RetireTaskForActor(actor, "按本次召回要求结束旧工作。");
                    EndFishingActivity(actor);
                }
                if (!card.Settled) CompleteChatAction(command, card, state, message, stillAwaiting);
                else
                {
                    if (card.AwaitingNativeSettlement && !stillAwaiting) --chat.PendingActions;
                    card.AwaitingNativeSettlement = stillAwaiting;
                    UpdateChatAction(run, card, state, message, recover: true);
                }
            });
            if (!issued)
            {
                if (job != null) job.GoalWormholePending = false;
                run.Consumed.Remove(dedup);
                if (!card.Settled) CompleteChatAction(command, card, "failed", "未能提交传送。");
                return;
            }
            MarkChatEffectAccepted(run);
            run.Authority.Commit(cost);
            if (job != null && chat.Goal == goal)
            {
                if (run.Semantics.WormholePermission == "allow") goal.ForbidWormhole = job.ForbidWormhole = false;
                ++goal.Version;
                ++chat.ControlEpoch;
                goal.PlanOrigins.Add((run.Id, run.PlayerText));
            }
        }
    }
}
