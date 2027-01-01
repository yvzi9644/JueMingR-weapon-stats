using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private const int MaxTaskSteps = 32, MaxTaskAttempts = 128;
        private readonly Dictionary<Guid, TaskJob> taskLedger = new Dictionary<Guid, TaskJob>();
        private readonly Queue<Guid> taskOrder = new Queue<Guid>();
        private readonly Dictionary<(Guid Owner, Guid Profile), Guid> taskLatest =
            new Dictionary<(Guid Owner, Guid Profile), Guid>();
        private Dictionary<string, TaskOperation> taskOperations;
        private static readonly IReadOnlyDictionary<string, object> NoTaskArguments = new Dictionary<string, object>();

        private sealed class TaskField
        {
            internal TaskField(string name, string kind = "string", bool required = false, int min = 0, int max = 120,
                params string[] options)
            { Name = name; Kind = kind; Required = required; Min = min; Max = max; Options = options; }
            internal string Name { get; }
            internal string Kind { get; }
            internal bool Required { get; }
            internal int Min { get; }
            internal int Max { get; }
            internal string[] Options { get; }
            internal bool Accepts(object value)
            {
                if (Kind == "boolean") return value is bool;
                if (Kind == "integer") return value is int number && number >= Min && number <= Max;
                return value is string text && text.Length >= Min && text.Length <= Max &&
                    (Options.Length == 0 || Array.IndexOf(Options, text) >= 0);
            }
            internal string Schema => $"\"{Name}\":{{\"type\":\"{Kind}\"" +
                (Kind == "integer" ? $",\"minimum\":{Min},\"maximum\":{Max}" :
                 Kind == "string" ? $",\"minLength\":{Min},\"maxLength\":{Max}" : "") +
                (Options.Length == 0 ? "" : ",\"enum\":[" + String.Join(",", Options.Select(SchemaLiteral)) + "]") + "}";
        }

        private sealed class TaskOperation
        {
            internal bool Observation, SeeksTravel;
            internal LlmToolDefinition Tool;
            internal TaskField[] Fields;
            internal Func<TaskExecution, CompanionTaskOutcome> Run;
            internal Action<TaskExecution> Cancel;
        }

        internal sealed class TaskJob
        {
            internal Microsoft.Xna.Framework.Point? SurveyPoint;
            internal int SurveyOre = -1;
            internal string SurveyPlace;
            internal uint SurveyObservedAt;
            internal Guid Id = Guid.NewGuid();
            internal Guid Command;
            internal Guid GoalId;
            internal Guid? ChatProcess;
            internal long ChatHistoryEpoch;
            internal bool ChatHistoryTextRetired;
            internal (long Revision, int Version, int Stage, string State, string Detail)? PublishedChatState;
            internal bool ForbidWormhole;
            internal CompanionTravelMethod TravelMethod;
            internal Microsoft.Xna.Framework.Point? SourcePylon, DestinationPylon;
            internal bool GoalWormholePending;
            internal bool RequireWorldSpawn;
            internal bool PreferObservedShore;
            internal long Revision;
            internal long? CopperNeeded;
            internal ChatSource? ExactFirstItem;
            internal CompanionTaskAttempt PriorStageReceipt;
            internal int GoalStepOffset;
            internal IReadOnlyDictionary<int, CompanionTaskAttempt> PriorGoalReceipts;
            internal IReadOnlyList<int?> GoalOutputMap;
            internal int FishingCarry, FishingCarryStep = -1;
            internal bool FishingPullPending;
            internal HashSet<string> FixedSiteReferences;
            internal (Rectangle Bounds, int Revision)[] SiteReadEvidence;
            internal int SiteEvidenceRevision;
            internal CompanionTaskIdentity Identity;
            internal string Title, State = "accepted", Detail = "任务已受理。";
            internal int Cursor, Iteration;
            internal uint EvaluatingSince, NextTick;
            internal bool WaitingForCondition;
            internal bool Paused;
            internal bool Independent;
            internal bool KeepControl;
            internal TaskTravel RetainedTravel;
            internal FishingActivity RetainedFishing;
            internal TaskTravel PausedTravel;
            internal TaskCombat PausedCombat;
            internal TaskExecution Current;
            internal TaskExecution RetiredExecution;
            internal ExtractionContinuation ExtractionResume;
            internal TaskExecution ArrivalStandby;
            internal List<CompanionTaskStep> Steps;
            internal int?[][] AccountingEffects;
            internal List<FishingAnchor> StepAnchors;
            internal Vector2 Departure;
            internal readonly List<CompanionTaskAttempt> Receipts = new List<CompanionTaskAttempt>();
            internal CompanionTaskSnapshot View;
            internal bool Active => State == "accepted" || State == "running" || State == "waiting" || State == "blocked" || State == "paused";
        }

        internal sealed class TaskExecution
        {
            private readonly Action<TaskExecution, CompanionTaskOutcome> settlement;
            internal TaskExecution(Action<TaskExecution, CompanionTaskOutcome> settlement) { this.settlement = settlement; }
            internal TaskJob Job;
            internal Actor Actor;
            internal string Operation;
            internal Guid AttemptId { get; } = Guid.NewGuid();
            internal int StepIndex, Iteration, ReceiptIndex = -1;
            internal bool Beginning = true;
            internal bool CaptureObservationEvidence;
            internal bool FishingBaitNotice;
            internal bool ArrivalStandbyRevoked, WorksiteReached;
            internal bool NativeWorkTrip;
            internal long? CopperNeeded;
            internal uint StartedAt;
            internal IReadOnlyDictionary<string, object> Arguments;
            internal FishingAnchor Anchor;
            internal object State;
            internal bool Issued { get; private set; }
            internal void MarkSubmitted() => Issued = true;
            // Native completion can outlive the plan. It updates this exact
            // attempt without recreating eligibility for any later step.
            internal void Settle(CompanionTaskOutcome result) => settlement?.Invoke(this, result);
            internal string Text(string key, string fallback = null) => Arguments.TryGetValue(key, out var value) ? (string)value : fallback;
            internal int Number(string key, int fallback = 0) => Arguments.TryGetValue(key, out var value) ? (int)value : fallback;
            internal bool Flag(string key, bool fallback = false) => Arguments.TryGetValue(key, out var value) ? (bool)value : fallback;
        }

        private static string SchemaLiteral(string value) => "\"" + value + "\"";

        private void RegisterTaskOperation(string id, string description, Func<TaskExecution, CompanionTaskOutcome> step,
            Action<TaskExecution> cancel = null, params TaskField[] fields) =>
            RegisterTaskDefinition(id, description, step, cancel, false, fields);

        private void RegisterTravelTaskOperation(string id, string description, Func<TaskExecution, CompanionTaskOutcome> step,
            Action<TaskExecution> cancel, params TaskField[] fields)
        {
            RegisterTaskOperation(id, description, step, cancel, fields);
            taskOperations[id].SeeksTravel = true;
        }

        private void RegisterTaskObservation(string id, string description, Func<TaskExecution, CompanionTaskOutcome> observe,
            params TaskField[] fields) => RegisterTaskDefinition(id, description, observe, null, true, fields);

        private void RegisterTaskDefinition(string id, string description, Func<TaskExecution, CompanionTaskOutcome> run,
            Action<TaskExecution> cancel, bool observation, TaskField[] fields)
        {
            string schema = "{\"type\":\"object\",\"additionalProperties\":false,\"properties\":{" +
                String.Join(",", fields.Select(field => field.Schema)) + "},\"required\":[" +
                String.Join(",", fields.Where(field => field.Required).Select(field => SchemaLiteral(field.Name))) + "]" +
                (id == "mine_area" ? MineAreaArgumentsShape : "") + "}";
            taskOperations.Add(id, new TaskOperation
            {
                Tool = new LlmToolDefinition(id, description, schema), Fields = fields, Run = run,
                Cancel = cancel, Observation = observation
            });
        }

        partial void RegisterResourceTaskOperations();
        partial void RegisterCraftTaskOperations();
        partial void RegisterItemUseTaskOperations();
        partial void RegisterServiceTaskOperations();
        partial void RegisterWorldTaskOperations();
        partial void PublishChatTaskFact(Guid ownerId, Guid profileId, string fact);

        private void EnsureTaskRegistry()
        {
            if (taskOperations != null) return;
            taskOperations = new Dictionary<string, TaskOperation>(StringComparer.Ordinal);
            RegisterMovementTaskOperations();
            RegisterResourceTaskOperations();
            RegisterCraftTaskOperations();
            RegisterItemUseTaskOperations();
            RegisterServiceTaskOperations();
            RegisterWorldTaskOperations();
        }

        internal LlmToolDefinition[] GetTaskCapabilities()
        {
            EnsureTaskRegistry();
            return taskOperations.Values.Select(value => value.Tool).ToArray();
        }

        internal CompanionTaskOutcome TryGetTaskObservation(CompanionTaskIdentity identity, string observation,
            IReadOnlyDictionary<string, object> arguments, FishingAnchor anchor) =>
            ReadTaskObservation(identity, observation, arguments, anchor, false);

        private CompanionTaskOutcome ReadChatTaskObservation(CompanionTaskIdentity identity, string observation,
            IReadOnlyDictionary<string, object> arguments, FishingAnchor anchor) =>
            ReadTaskObservation(identity, observation, arguments, anchor, true);

        private CompanionTaskOutcome ReadTaskObservation(CompanionTaskIdentity identity, string observation,
            IReadOnlyDictionary<string, object> arguments, FishingAnchor anchor, bool captureEvidence)
        {
            if (!TaskActor(identity, out var actor)) return TaskOutcome("rejected", "当前队友或世界已变化。");
            EnsureTaskRegistry();
            if (String.IsNullOrEmpty(observation) || !taskOperations.TryGetValue(observation, out var operation))
                return TaskOutcome("rejected", "找不到此查询能力。");
            if (!operation.Observation) return TaskOutcome("rejected", "这项能力会执行动作，不能用作观察。");
            if (!TaskArgumentsValid(operation, arguments ?? NoTaskArguments, false, out var error))
                return TaskOutcome("rejected", error);
            try
            {
                return operation.Run(new TaskExecution(null) { Actor = actor, Arguments = arguments ?? NoTaskArguments, Anchor = anchor,
                    CaptureObservationEvidence = captureEvidence });
            }
            catch (Exception) { return TaskOutcome("failed", "当前查询未完成。"); }
        }

        internal CompanionTaskSnapshot SubmitTask(CompanionTaskIdentity identity, string title,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor, Guid commandId) =>
            SubmitGoalTask(identity, title, steps, sendAnchor, commandId, Guid.Empty, false);

        private CompanionTaskSnapshot SubmitGoalTask(CompanionTaskIdentity identity, string title,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor, Guid commandId,
            Guid goalId, bool forbidWormhole, ChatSource? exactFirstItem = null, CompanionTaskAttempt priorStageReceipt = null,
            int goalStepOffset = 0, IReadOnlyDictionary<int, CompanionTaskAttempt> priorGoalReceipts = null,
            Guid? chatProcess = null, long chatHistoryEpoch = 0, bool requireWorldSpawn = false, bool preferObservedShore = false,
            CompanionTravelMethod travelMethod = CompanionTravelMethod.Automatic, Microsoft.Xna.Framework.Point? sourcePylon = null,
            Microsoft.Xna.Framework.Point? destinationPylon = null, IReadOnlyList<int?> goalOutputMap = null, bool hasLaterCombat = false) =>
            SubmitGoalTaskCore(identity, title, steps, sendAnchor, commandId, goalId, forbidWormhole, exactFirstItem, priorStageReceipt,
                goalStepOffset, priorGoalReceipts, chatProcess, chatHistoryEpoch, requireWorldSpawn, preferObservedShore,
                travelMethod, sourcePylon, destinationPylon, goalOutputMap, hasLaterCombat: hasLaterCombat);

        private CompanionTaskSnapshot SubmitGoalTaskCore(CompanionTaskIdentity identity, string title,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor, Guid commandId,
            Guid goalId, bool forbidWormhole, ChatSource? exactFirstItem = null, CompanionTaskAttempt priorStageReceipt = null,
            int goalStepOffset = 0, IReadOnlyDictionary<int, CompanionTaskAttempt> priorGoalReceipts = null,
            Guid? chatProcess = null, long chatHistoryEpoch = 0, bool requireWorldSpawn = false, bool preferObservedShore = false,
            CompanionTravelMethod travelMethod = CompanionTravelMethod.Automatic, Microsoft.Xna.Framework.Point? sourcePylon = null,
            Microsoft.Xna.Framework.Point? destinationPylon = null, IReadOnlyList<int?> goalOutputMap = null,
            Action<TaskJob> installGoalAdmission = null, bool hasLaterCombat = false)
        {
            if (!TaskActor(identity, out var actor)) return TaskRejected(title, "队友未加入、世界已退出或身体已更换。");
            if (commandId == Guid.Empty) return TaskRejected(title, "缺少玩家指令身份。");
            foreach (var prior in taskLedger.Values)
                if (prior.Command == commandId && SameTaskIdentity(prior.Identity, identity)) return prior.View;
            if (!ValidateTaskSteps(steps, 0, out var error)) return TaskRejected(title, error);
            if (goalOutputMap != null && goalOutputMap.Count != steps.Count)
                return TaskRejected(title, "实际步骤与目标回执槽不相符。");
            var pendingPull = actor.FishingLine.PullAttempt?.Job;
            if (goalId != Guid.Empty && pendingPull?.GoalId == goalId &&
                pendingPull.FishingPullPending && steps.Any(RunsSiteFishing))
                return TaskRejected(title, "上一竿已经收线，正在等待原版渔获回执。");
            if (actor.TaskWork != null) EndTask(actor, actor.TaskWork, "cancelled", "任务已被新的行动替换。");
            ClearTaskControl(actor);
            // A combat replacement may still fail before reaching its
            // worksite or finding a valid target. A staged goal may admit its
            // approach first. Keep the hold until its real combat takeover.
            bool carriesCeaseFire = actor.TaskCeaseFire != null &&
                (goalId != Guid.Empty && actor.TaskCeaseFire.GoalId == goalId || hasLaterCombat || steps.Any(TakesTaskCombat));
            if (!carriesCeaseFire) actor.TaskCeaseFire = null;
            var job = new TaskJob
            {
                Command = commandId, GoalId = goalId, ForbidWormhole = forbidWormhole, Identity = identity, ExactFirstItem = exactFirstItem,
                ChatProcess = chatProcess, ChatHistoryEpoch = chatHistoryEpoch,
                // A replacement can publish new activity after a clear while
                // its inherited title and native input still belong to the old history.
                ChatHistoryTextRetired = chatProcess.HasValue && goalId != Guid.Empty &&
                    chats.TryGetValue((identity.OwnerId, identity.ProfileId), out var chat) &&
                    chat.Goal?.Id == goalId && chat.Goal.HistoryTextRetired,
                RequireWorldSpawn = requireWorldSpawn,
                TravelMethod = travelMethod, SourcePylon = sourcePylon, DestinationPylon = destinationPylon,
                PreferObservedShore = preferObservedShore,
                PriorStageReceipt = priorStageReceipt, GoalStepOffset = goalStepOffset, PriorGoalReceipts = priorGoalReceipts,
                GoalOutputMap = goalOutputMap,
                Title = String.IsNullOrWhiteSpace(title) ? "队友任务" : title.Trim(),
                Steps = new List<CompanionTaskStep>(steps), StepAnchors = Enumerable.Repeat(sendAnchor, steps.Count).ToList(),
                Departure = CompanionNativeContact.Feet(actor.Body), Independent = steps.Any(IndependentTaskStep)
            };
            if (job.Title.Length > 100) job.Title = job.Title.Substring(0, 100);
            actor.TaskWork = job;
            if (carriesCeaseFire) actor.TaskCeaseFire = job;
            if (job.Independent)
            {
                // Suppress Follow from admission through substeps. A model
                // failure or rejected replacement never changes that lease.
                actor.Behavior.Navigator.IntentChanged(actor.Mobility);
                actor.AutoTeleport?.ResetObservation();
            }
            taskLedger.Add(job.Id, job);
            taskOrder.Enqueue(job.Id);
            taskLatest[(identity.OwnerId, identity.ProfileId)] = job.Id;
            // The first observation must see the goal's already validated association and stage.
            installGoalAdmission?.Invoke(job);
            TrimTaskLedger();
            PublishTask(job, true);
            return job.View;
        }

        private static bool IndependentTaskStep(CompanionTaskStep step) => step.Operation == "move_to" || step.Operation == "return_to_spawn" ||
            step.Operation == "use_item" && step.Arguments.TryGetValue("item_type", out var used) && used is int type &&
                ItemTeleportKind(type) != ChatItemTeleport.None ||
            step.Operation == "investigate_site" && StepText(step.Arguments, "finish") != "observe" ||
            step.Operation == "fish_at" ||
            step.Operation == "mine_area" || step.Operation == "clear_area" || step.Operation == "world_use" || step.Operation == "extract_item" ||
            step.Operation == "build_projection" || step.Operation == "shimmer_item" || step.Operation == "catch_critter";

        private static bool TakesTaskCombat(CompanionTaskStep step) =>
            step.Operation == "attack_npc" || step.Operation == "guard" || step.Operation == "clear_area" ||
                step.Operation == "trigger_event" && (StepText(step.Arguments, "event") == "empress" ||
                    step.Each.Any(binding => StepText(binding, "event") == "empress"));

        internal CompanionTaskSnapshot AppendTask(CompanionTaskIdentity identity, Guid taskId,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor) =>
            EditTaskTail(identity, taskId, steps, sendAnchor, replace: false);

        internal CompanionTaskSnapshot ReplaceTaskTail(CompanionTaskIdentity identity, Guid taskId,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor) =>
            EditTaskTail(identity, taskId, steps, sendAnchor, replace: true);

        private CompanionTaskSnapshot EditTaskTail(CompanionTaskIdentity identity, Guid taskId,
            IReadOnlyList<CompanionTaskStep> steps, FishingAnchor sendAnchor, bool replace)
        {
            if (!TaskActor(identity, out var actor) || actor.TaskWork?.Id != taskId)
                return TaskRejected("", "任务已结束或不属于这名队友。");
            var job = actor.TaskWork;
            int retained = replace ? job.Cursor + (job.Current != null || job.Iteration != 0 ? 1 : 0) : job.Steps.Count;
            if (!ValidateTaskSteps(steps, retained, out var error) ||
                job.Steps.Take(retained).Sum(TaskRepeats) + steps.Sum(TaskRepeats) > MaxTaskAttempts)
                return TaskRejected(job.Title, error ?? "任务尝试次数超出上限。");
            // An admitted native action keeps its inputs. Only new steps
            // receive the new message's here anchor; task_target is explicit.
            if (replace)
            {
                job.Steps.RemoveRange(retained, job.Steps.Count - retained);
                job.StepAnchors.RemoveRange(retained, job.StepAnchors.Count - retained);
                if (job.Cursor == retained) job.WaitingForCondition = false;
            }
            job.Steps.AddRange(steps);
            job.StepAnchors.AddRange(Enumerable.Repeat(sendAnchor, steps.Count));
            if (!job.Independent && steps.Any(IndependentTaskStep))
            {
                job.Independent = true;
                actor.Behavior.Navigator.IntentChanged(actor.Mobility);
                actor.AutoTeleport?.ResetObservation();
            }
            job.Detail = "已更新后续步骤。";
            PublishTask(job, true);
            return job.View;
        }

        internal CompanionTaskSnapshot PauseTask(CompanionTaskIdentity identity, Guid taskId, bool paused)
        {
            if (!TaskActor(identity, out var actor))
                return TaskRejected("", "任务已结束或不属于这名队友。");
            var job = actor.TaskWork ?? actor.ContinuousSiteFishing?.Job;
            if (job?.Id != taskId) return TaskRejected("", "任务已结束或不属于这名队友。");
            if (job.Paused == paused) return job.View;
            job.Paused = paused;
            if (paused)
            {
                job.PausedTravel = actor.TaskTravel;
                job.PausedCombat = actor.TaskCombat;
                SetTaskTravel(actor, new TaskTravel { Feet = CompanionNativeContact.Feet(actor.Body), Name = "暂停位置" });
                actor.TaskCombat = null;
            }
            else
            {
                SetTaskTravel(actor, job.PausedTravel);
                actor.TaskCombat = job.PausedCombat;
                job.PausedTravel = null;
                job.PausedCombat = null;
            }
            ChangeTask(job, paused ? "paused" : actor.TaskWork == null ? "succeeded" : "running",
                paused ? "任务已暂停，已提交的动作继续结算。" : "已恢复任务。", true);
            return job.View;
        }

        internal CompanionTaskSnapshot GetTask(Guid ownerId, Guid profileId, Guid? taskId = null)
        {
            if (ChatProfile(ownerId, profileId) == null) return null;
            if (taskId.HasValue)
                return taskLedger.TryGetValue(taskId.Value, out var job) && job.Identity.OwnerId == ownerId &&
                    job.Identity.ProfileId == profileId ? job.View : null;
            if (actors.TryGetValue(profileId, out var actor))
            {
                if (actor.TaskWork != null) return actor.TaskWork.View;
                if (actor.TaskControlId != Guid.Empty && taskLedger.TryGetValue(actor.TaskControlId,out var control)) return control.View;
                if (actor.TaskCeaseFire != null) return actor.TaskCeaseFire.View;
            }
            return taskLatest.TryGetValue((ownerId, profileId), out Guid recentId) &&
                taskLedger.TryGetValue(recentId,out var recent) ? recent.View : null;
        }

        internal bool CanStopTask(Guid ownerId,Guid profileId,Guid taskId) => taskId != Guid.Empty &&
            ChatProfile(ownerId,profileId) != null && actors.TryGetValue(profileId,out var actor) &&
            (actor.TaskWork?.Id == taskId || actor.TaskControlId == taskId || actor.TaskCeaseFire?.Id == taskId ||
                IsCurrentGoalTask(ownerId, profileId, taskId));

        internal CompanionTaskSnapshot StopTask(Guid ownerId, Guid profileId, Guid? taskId = null)
        {
            if (Thread.CurrentThread.ManagedThreadId != itemThread || ChatProfile(ownerId, profileId) == null ||
                !actors.TryGetValue(profileId, out var actor))
                return TaskRejected("", "当前队友无法停止任务。");
            var job = actor.TaskWork;
            if (job == null && actor.TaskControlId != Guid.Empty) taskLedger.TryGetValue(actor.TaskControlId,out job);
            if (job == null) job = actor.TaskCeaseFire;
            if (job == null && chats.TryGetValue((ownerId, profileId), out var chat) && chat.Goal != null &&
                IsCurrentGoalTask(ownerId, profileId, chat.Goal.TaskId)) taskLedger.TryGetValue(chat.Goal.TaskId, out job);
            if (job == null || taskId.HasValue && taskId != job.Id)
                return TaskRejected("", "指定的任务已结束或不属于这名队友。");
            if (chats.TryGetValue((ownerId, profileId), out var conversation) && conversation.Goal?.TaskId == job.Id)
            {
                conversation.Goal.AwaitingBody = false;
                conversation.Goal.Cancelled = true;
                conversation.Goal.PlanPending = false;
            }
            if (ReferenceEquals(actor.TaskWork, job)) RetireTaskForActor(actor, "已停止当前任务。");
            else
            {
                string detail = FishingConclusion(actor.ContinuousSiteFishing, "已停止持续活动。");
                ClearTaskControl(actor);
                if (ReferenceEquals(actor.TaskCeaseFire, job)) actor.TaskCeaseFire = null;
                ChangeTask(job, "cancelled", detail, true);
            }
            return job.View;
        }

        private bool RetireTaskForActor(Actor actor, string reason, bool preserveCompleted = false, TaskJob continuingCeaseFire = null)
        {
            bool had = actor.TaskWork != null || actor.TaskTravel != null || actor.TaskCombat != null || actor.TaskCeaseFire != null;
            if (!ReferenceEquals(actor.TaskCeaseFire, continuingCeaseFire)) actor.TaskCeaseFire = null;
            if (actor.TaskWork != null) EndTask(actor, actor.TaskWork, "cancelled", reason);
            // Taking manual control releases a settled hold without changing its actual outcome.
            // A task with later live goal stages still needs explicit retirement.
            else if (actor.TaskControlId != Guid.Empty && taskLedger.TryGetValue(actor.TaskControlId, out var held) &&
                (!preserveCompleted || held.State != "succeeded" || IsCurrentGoalTask(actor.Profile.OwnerId, actor.Profile.Id, held.Id)))
                ChangeTask(held,"cancelled",FishingConclusion(actor.ContinuousSiteFishing, reason),true);
            ClearTaskControl(actor);
            return had;
        }

        private void TrimTaskLedger()
        {
            int inspected = taskOrder.Count;
            while (taskOrder.Count > 64 && inspected-- > 0)
            {
                Guid id = taskOrder.Dequeue();
                var job = taskLedger[id];
                if (job.Active || TaskNativePending(job) || extractionDrops.Values.Any(drop => drop.Owner.Job == job && ExtractionDropCurrent(drop)) ||
                    actors.TryGetValue(job.Identity.ProfileId,out var actor) &&
                        (actor.TaskControlId == id || ReferenceEquals(actor.TaskCeaseFire, job)) ||
                    PreserveGoalReceipt(job)) taskOrder.Enqueue(id);
                else
                {
                    taskLedger.Remove(id);
                    var key = (job.Identity.OwnerId, job.Identity.ProfileId);
                    if (taskLatest.TryGetValue(key, out Guid latest) && latest == id) taskLatest.Remove(key);
                }
            }
        }

        private bool TaskActor(CompanionTaskIdentity identity, out Actor actor)
        {
            actor = null;
            return Thread.CurrentThread.ManagedThreadId == itemThread && identity.WorldSession == session &&
                ChatProfile(identity.OwnerId, identity.ProfileId)?.DataEpoch == identity.DataEpoch &&
                TryFishingActor(identity.OwnerId, identity.ProfileId, out actor) && actor.Generation == identity.Activation;
        }

        private static bool SameTaskIdentity(CompanionTaskIdentity left, CompanionTaskIdentity right) =>
            left.OwnerId == right.OwnerId && left.ProfileId == right.ProfileId && left.WorldSession == right.WorldSession &&
            left.Activation == right.Activation && left.DataEpoch == right.DataEpoch;

        private static CompanionTaskSnapshot TaskRejected(string title, string reason) =>
            new CompanionTaskSnapshot(Guid.Empty, "rejected", title, 0, 0, reason, Array.Empty<CompanionTaskAttempt>());
        private static CompanionTaskOutcome TaskOutcome(string state, string text, int completed = 0, string value = null, string reason = null,
            string observationEvidence = null) => new CompanionTaskOutcome(state, text, completed, value, reason, observationEvidence);

        private static bool TaskArgumentsValid(TaskOperation op, IReadOnlyDictionary<string, object> args, bool allowReferences,
            out string reason)
        {
            foreach (string name in args.Keys)
                if (!op.Fields.Any(field => field.Name == name))
                { reason = "不支持此参数：" + name; return false; }
            foreach (var field in op.Fields)
            {
                if (args.TryGetValue(field.Name, out var value))
                {
                    if (allowReferences && IsStepReference(value as string) || field.Accepts(value)) continue;
                    reason = "参数类型或范围不符：" + field.Name;
                    return false;
                }
                if (field.Required) { reason = "缺少参数：" + field.Name; return false; }
            }
            if (op.Tool.Name == "mine_area" && (args.ContainsKey("amount") == args.ContainsKey("extent") ||
                args.ContainsKey("extent") && !Equals(StepText(args, "mode"), "break")))
            { reason = "请填写挖掘数量，或用 extent=all 与 mode=break 指定全挖。"; return false; }
            reason = null;
            return true;
        }

        private static bool IsStepReference(string text) => text == "$previous" ||
            text != null && text.StartsWith("$step.", StringComparison.Ordinal) &&
            Int32.TryParse(text.Substring(6), NumberStyles.None, CultureInfo.InvariantCulture, out _);

        private static int TaskRepeats(CompanionTaskStep step) => step.Each.Count > 0 ? step.Each.Count : step.Repeat;

        private bool ValidateTaskSteps(IReadOnlyList<CompanionTaskStep> steps, int previous, out string error)
        {
            error = "任务步骤为空或超过容量。";
            if (steps == null || steps.Count == 0 || steps.Count + previous > MaxTaskSteps) return false;
            EnsureTaskRegistry();
            int total = 0;
            foreach (var node in steps)
            {
                error = "无效的任务步骤或重复数量。";
                if (node == null || String.IsNullOrEmpty(node.Operation) || node.Repeat < 1 || node.Repeat > 64 ||
                    node.Each.Count > 64 || node.Each.Count > 0 && node.Repeat != 1 || (total += TaskRepeats(node)) > MaxTaskAttempts)
                    return false;
                error = "队友没有登记此操作：" + node.Operation;
                if (!taskOperations.TryGetValue(node.Operation, out var op)) return false;
                if (node.Each.Count == 0)
                { if (!TaskArgumentsValid(op, node.Arguments, true, out error)) return false; }
                else
                    foreach (var binding in node.Each)
                        if (!TaskArgumentsValid(op, MergeTaskArguments(node.Arguments, binding), true, out error)) return false;
                var condition = node.Condition;
                if (condition == null) continue;
                error = "等待条件无效。";
                if (String.IsNullOrEmpty(condition.Observation) || !taskOperations.TryGetValue(condition.Observation, out var observation) ||
                    !observation.Observation || condition.Wait && (condition.TimeoutTicks < 1 || condition.TimeoutTicks > 216000))
                    return false;
                if (!TaskArgumentsValid(observation, condition.Arguments, true, out error)) return false;
            }
            error = null;
            return true;
        }

        private static IReadOnlyDictionary<string, object> MergeTaskArguments(IReadOnlyDictionary<string, object> shared,
            IReadOnlyDictionary<string, object> binding)
        {
            var merged = shared.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            foreach (var pair in binding) merged[pair.Key] = pair.Value;
            return merged;
        }

        private static IReadOnlyDictionary<string, object> ResolveTaskArguments(TaskJob job, TaskOperation operation,
            IReadOnlyDictionary<string, object> args, out string missingReceipt)
        {
            missingReceipt = null;
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var pair in args)
            {
                object value = pair.Value;
                if (IsStepReference(value as string))
                {
                    string text = (string)value;
                    bool adjacent = text == "$previous";
                    int slot = adjacent ? -1 : Int32.Parse(text.Substring(6), CultureInfo.InvariantCulture);
                    int index = adjacent ? job.Cursor - 1 : slot - job.GoalStepOffset;
                    if (job.GoalOutputMap != null)
                    {
                        // Old textual positions refer to the declared effect's
                        // slot. Optional observation inserted at runtime has
                        // no slot and cannot steal $previous or $step.N.
                        index = job.Cursor - 1;
                        while (index >= 0 && (adjacent ? !job.GoalOutputMap[index].HasValue : job.GoalOutputMap[index] != slot)) index--;
                    }
                    // A slot records the native result of its actual final
                    // attempt. An older iteration cannot cover a skipped or
                    // unavailable receipt that a later step depends on.
                    var prior = index >= 0 && index < job.Cursor ?
                        job.Receipts.LastOrDefault(item => item.StepIndex == index) : null;
                    if (adjacent && index == -1) prior = job.PriorStageReceipt;
                    if (!adjacent && index < 0) job.PriorGoalReceipts?.TryGetValue(slot, out prior);
                    value = UsableGoalOutput(prior) ? prior.Value : null;
                    if (value == null && missingReceipt == null)
                        missingReceipt = text + (prior == null ? " 没有任务回执。" : prior.State == "skipped" ?
                            " 指向已跳过的步骤。" : prior.State != "succeeded" ? " 指向尚未成功的步骤。" : " 未返回可用结果。");
                    if (operation.Fields.Any(field => field.Name == pair.Key && field.Kind == "integer") &&
                        Int32.TryParse(value as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)) value = count;
                }
                result[pair.Key] = value;
            }
            return result;
        }

        private static int? NativeGoalSlot(TaskJob job, int stepIndex) => job.GoalOutputMap == null ?
            job.GoalStepOffset + stepIndex : job.GoalOutputMap[stepIndex];

        private void PumpTask(Actor actor)
        {
            var job = actor.TaskWork;
            if (job == null)
            {
                PumpContinuousSiteFishing(actor);
                return;
            }
            if (unchecked((int)(Main.GameUpdateCount - job.NextTick)) < 0) return;
            job.NextTick = Main.GameUpdateCount + 1;
            if (!TaskActor(job.Identity, out _))
            { EndTask(actor, job, "cancelled", "世界、队友身体或档案已变化。"); ClearTaskControl(actor); return; }
            if (job.Current?.State is BlueprintWork work && work.Order != null)
            {
                PumpConstruction(job.Current, work);
                return;
            }
            if (job.ArrivalStandby is TaskExecution arrival)
            {
                if (!OwnsArrivalStandby(arrival))
                {
                    EndTask(actor, job, "cancelled", "待命指令已失效。");
                    return;
                }
                if (ReferenceEquals(job.Current, arrival))
                {
                    // A closed fence without a 65 ends this wait even if the
                    // last unconfirmed result was identical to its receipt.
                    if (!ReferenceEquals(actor.Supplies.ChatTeleportPending, arrival.State))
                        EndTask(actor, job, "unconfirmed", "原版未返回可确认的传送结果。");
                    return;
                }
                if (job.Paused) return;
                job.ArrivalStandby = null;
            }
            if (job.Paused || job.GoalWormholePending) return;
            var node = job.Steps[job.Cursor];
            CompanionTaskOutcome outcome;
            try
            {
                var operation = taskOperations[node.Operation];
                if (job.Current == null)
                {
                    var resumed = ResumingExtractionIteration(job, job.Cursor, job.Iteration);
                    // A settled native debit proves this iteration already
                    // passed its start condition. Its debit may make it false.
                    if (resumed == null && !TaskConditionReady(actor, job, node.Condition)) return;
                    string missingReceipt = null;
                    var args = resumed?.RemainingArguments ?? ResolveTaskArguments(job, operation, node.Each.Count == 0 ? node.Arguments :
                        MergeTaskArguments(node.Arguments, node.Each[job.Iteration]), out missingReceipt);
                    if (missingReceipt != null) { EndTask(actor, job, "failed", missingReceipt); return; }
                    if (!TaskArgumentsValid(operation, args, false, out var reason))
                    { EndTask(actor, job, "failed", reason); return; }
                    job.Current = new TaskExecution(SettleTaskStep)
                    {
                        Job = job, Actor = actor, Operation = node.Operation, StartedAt = Main.GameUpdateCount,
                        StepIndex = job.Cursor, Iteration = job.Iteration, Arguments = args, Anchor = job.StepAnchors[job.Cursor]
                    };
                }
                var executing = job.Current;
                outcome = operation.Run(executing);
                executing.Beginning = false;
                if (!ReferenceEquals(job.Current, executing)) return; // A synchronous native callback already settled it.
            }
            catch (Exception) { outcome = TaskOutcome(job.Current?.Issued == true ? "unconfirmed" : "failed", "动作结果未能完成核对。"); }
            if (job.Current != null) SettleTaskStep(job.Current, outcome);
            else EndTask(actor, job, "failed", outcome.Detail);
        }

        private bool TaskConditionReady(Actor actor, TaskJob job, CompanionTaskCondition condition)
        {
            if (condition == null) return true;
            var arguments = ResolveTaskArguments(job, taskOperations[condition.Observation], condition.Arguments, out string missingReceipt);
            if (missingReceipt != null) { EndTask(actor, job, "failed", missingReceipt); return false; }
            var result = TryGetTaskObservation(job.Identity, condition.Observation, arguments, job.StepAnchors[job.Cursor]);
            if (result.State == "succeeded" && Boolean.TryParse(result.Value, out bool flag) && flag == condition.Expected)
            { job.WaitingForCondition = false; return true; }
            if (result.State == "succeeded" && !condition.Wait && Boolean.TryParse(result.Value, out _))
            {
                var node = job.Steps[job.Cursor];
                int count = TaskRepeats(node) - job.Iteration;
                job.Receipts.Add(new CompanionTaskAttempt(Guid.NewGuid(),job.Cursor,job.Iteration,node.Operation,
                    TaskOutcome("skipped",count == 1 ? "条件不满足，本步未执行。" : "条件不满足，已跳过本步余下 " + count + " 次。")));
                job.Iteration += count - 1;
                AdvanceTaskStep(actor, job);
                return false;
            }
            if (!condition.Wait || result.State == "rejected" || result.State == "failed")
            { EndTask(actor, job, "failed", result.Detail); return false; }
            if (!job.WaitingForCondition) { job.WaitingForCondition = true; job.EvaluatingSince = Main.GameUpdateCount; }
            if (Main.GameUpdateCount - job.EvaluatingSince >= condition.TimeoutTicks)
            { EndTask(actor, job, "failed", "等待条件超时：" + result.Detail); return false; }
            job.NextTick = Main.GameUpdateCount + 12;
            ChangeTask(job, "waiting", result.Detail, false);
            return false;
        }

        private void SettleTaskStep(TaskExecution execution, CompanionTaskOutcome outcome)
        {
            if (Thread.CurrentThread.ManagedThreadId != itemThread || outcome == null) return;
            var job = execution.Job;
            bool current = job.Active && ReferenceEquals(job.Current, execution);
            bool waitingForArrival = ReferenceEquals(job.ArrivalStandby, execution);
            if (current && waitingForArrival && !OwnsArrivalStandby(execution))
            {
                EndTask(execution.Actor, job, "cancelled", "待命指令已失效。");
                current = false;
            }
            if (execution.ReceiptIndex < 0 && !current) return;
            var old = execution.ReceiptIndex < 0 ? null : job.Receipts[execution.ReceiptIndex];
            if (current) SaveSiteFailureEvidence(execution, outcome.State);
            outcome = RetainFishingEffect(execution, RetainExtractionDebit(execution, outcome));
            if (current) job.CopperNeeded = execution.CopperNeeded;
            long copperSpent = execution.State is ServiceVisit visit ? visit.Spent : 0;
            if (old != null && old.State == outcome.State && old.Detail == outcome.Detail &&
                old.Completed == outcome.Completed && old.Value == outcome.Value && old.Reason == outcome.Reason &&
                old.Issued == execution.Issued && old.CopperSpent == copperSpent)
            {
                if (current && !job.Paused && (job.State != outcome.State || job.Detail != outcome.Detail))
                    ChangeTask(job,outcome.State,outcome.Detail,false);
                return;
            }
            var receipt = new CompanionTaskAttempt(execution.AttemptId, execution.StepIndex, execution.Iteration, execution.Operation,
                outcome, execution.Issued, copperSpent);
            if (execution.ReceiptIndex < 0)
            { execution.ReceiptIndex = job.Receipts.Count; job.Receipts.Add(receipt); }
            else job.Receipts[execution.ReceiptIndex] = receipt;
            if (!current)
            {
                // A submitted attempt may resolve after the task released
                // its controls. Record the actual resolved part without
                // starting another body action or reviving a cancelled job.
                if (job.State == "unconfirmed" && old?.State == "unconfirmed" &&
                    (outcome.State == "succeeded" || outcome.State == "failed" || outcome.State == "partial"))
                {
                    if (outcome.State == "succeeded" && job.Cursor == execution.StepIndex && job.Iteration == execution.Iteration)
                    {
                        if (++job.Iteration >= TaskRepeats(job.Steps[job.Cursor])) { job.Cursor++; job.Iteration = 0; }
                        job.State = job.Cursor == job.Steps.Count ? "succeeded" : "partial";
                    }
                    else job.State = outcome.State;
                    job.Detail = outcome.Detail;
                }
                PublishTask(job, false);
                if (job.ChatProcess.HasValue)
                    PublishTaskChatState(job, job.Title + " · " + outcome.Detail +
                        (execution.ArrivalStandbyRevoked && outcome.State == "succeeded" ? "待命指令已失效。" : ""),
                        execution.AttemptId);
                else PublishChatTaskFact(job.Identity.OwnerId, job.Identity.ProfileId, job.Title + " · " + outcome.Detail);
                return;
            }
            if (outcome.State == "unconfirmed" && execution.Issued && execution.State is ItemOnce item &&
                item.ChatFinishWasReported && item.ChatTeleportSubmitted && !item.ChatTeleportObserved &&
                ReferenceEquals(execution.Actor.Supplies.ChatTeleportPending, item) && OwnsArrivalStandby(execution))
            {
                // The hand has finished locally. Retain only the already
                // authorized passive tail while its own native reply is pending.
                // No task tick can reissue the item or start the tail early.
                job.ArrivalStandby = execution;
                ChangeTask(job, job.Paused ? "paused" : "waiting", outcome.Detail + "等待原版传送确认后再待命。", true);
                return;
            }
            switch (outcome.State)
            {
                case "running":
                case "waiting":
                case "blocked":
                    ChangeTask(job, job.Paused ? "paused" : outcome.State, outcome.Detail, false);
                    break;
                case "succeeded":
                    job.Current = null;
                    if (job.KeepControl)
                    {
                        // Retain only the actual handoff from this step. An
                        // ordinary later job step may take a different stand.
                        job.RetainedTravel = execution.Actor.TaskTravel;
                        job.RetainedFishing = execution.Actor.Fishing;
                        job.KeepControl = false;
                    }
                    // A field commission publishes its actual arrival or
                    // wet-float receipt. Pure site observations never store
                    // SiteWork and keep their private reference rows scoped.
                    string fieldReceipt = execution.Operation == "investigate_site" && execution.State is SiteWork || RunsFishingCatch(execution) ||
                        execution.Operation == "mine_area" || execution.Operation == "return_to_spawn" ? outcome.Detail : null;
                    if (execution.Operation == "stand_by" && job.Receipts.LastOrDefault(row =>
                        row.StepIndex == execution.StepIndex - 1 && ConfirmedItemTeleport(row)) is CompanionTaskAttempt spawn)
                        fieldReceipt = spawn.Detail + "队友在抵达处等候。";
                    if (job.SurveyPoint.HasValue && execution.Operation == "stand_by" &&
                        job.Receipts.LastOrDefault(row => row.Operation == "investigate_site" && row.State == "succeeded") is CompanionTaskAttempt survey)
                        fieldReceipt = survey.Detail + "队友正在该处等候。";
                    AdvanceTaskStep(execution.Actor, job, fieldReceipt);
                    if (waitingForArrival)
                        PublishTaskChatState(job, job.Title + " · " + outcome.Detail, execution.AttemptId);
                    break;
                default:
                    EndTask(execution.Actor, job, outcome.State == "rejected" ? "failed" : outcome.State, outcome.Detail);
                    break;
            }
        }

        private bool OwnsArrivalStandby(TaskExecution execution)
        {
            var job = execution.Job;
            int itemStep = execution.StepIndex;
            bool retained = ReferenceEquals(job.ArrivalStandby, execution);
            // The original ItemOnce receipt already authenticates callbacks
            // inside its borrowed native player scope. Archive ownership is
            // rechecked by PumpTask in the human frame before any action.
            if (!job.ChatProcess.HasValue || !ReferenceEquals(execution.Actor.TaskWork, job) ||
                (execution.Operation != "use_item" && execution.Operation != "return_to_spawn") ||
                job.Cursor != itemStep && (!retained || job.Cursor != itemStep + 1) ||
                itemStep + 2 != job.Steps.Count || TaskRepeats(job.Steps[itemStep]) != 1) return false;
            var tail = job.Steps[itemStep + 1];
            return tail.Operation == "stand_by" && tail.Condition == null && TaskRepeats(tail) == 1 && tail.Each.Count == 0 &&
                chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) && chat.Goal is ChatGoal goal &&
                goal.TaskId == job.Id && !goal.Cancelled && !goal.AwaitingBody &&
                (goal.Stages == null || goal.NextStage + goal.AdmittedStages == goal.Stages.Count) &&
                (retained || goal.Permission?.GroundsFutureFinish("stand_by") == true);
        }

        private static bool ConfirmedItemTeleport(CompanionTaskAttempt row) => row.State == "succeeded" &&
            (row.Operation == "return_to_spawn" || row.Operation == "use_item" &&
                Int32.TryParse(row.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int type) &&
                ItemTeleportKind(type) != ChatItemTeleport.None);

        private void AdvanceTaskStep(Actor actor, TaskJob job, string finalDetail = null)
        {
            if (++job.Iteration >= TaskRepeats(job.Steps[job.Cursor]))
            { job.Cursor++; job.Iteration = 0; }
            if (job.Cursor == job.Steps.Count)
            {
                int skipped = job.Receipts.Count(receipt=>receipt.State=="skipped");
                // A successful prerequisite observation does not stand in for
                // a skipped action. A job consisting of observations may
                // complete from its own real observation receipts.
                bool hasWork = job.Steps.Any(step => !IsGoalObservation(step));
                bool completedWork = job.Receipts.Any(row => row.State == "succeeded" &&
                    (!hasWork || !IsGoalObservation(job.Steps[row.StepIndex])));
                if (!completedWork && skipped > 0) EndTask(actor,job,"skipped","条件均未满足，未执行任务动作。");
                else EndTask(actor,job,"succeeded",skipped == 0 ? finalDetail ?? "任务已完成。" : "已完成满足条件的步骤，部分步骤未执行。");
            }
            else ChangeTask(job, job.Paused ? "paused" : "running", "已结算前一步，准备下一步。", false);
        }

        private void EndTask(Actor actor, TaskJob job, string state, string detail)
        {
            var step = job.Current;
            if (step?.State is BlueprintWork work && work.Order != null)
            {
                FinishConstruction(step, state, detail);
                return;
            }
            if (step != null) job.RetiredExecution = step;
            job.Current = null;
            if (state == "cancelled" && job.ArrivalStandby is TaskExecution arrival)
                arrival.ArrivalStandbyRevoked = true;
            job.ArrivalStandby = null;
            if (ReferenceEquals(actor.TaskWork, job)) actor.TaskWork = null;
            job.State = state;
            if (state == "cancelled") detail = FishingConclusion(step, detail);
            job.Detail = detail;
            if (step != null)
            {
                try { taskOperations[step.Operation].Cancel?.Invoke(step); }
                catch (Exception) { /* The owner's native completion remains authoritative. */ }
                if (state == "cancelled" && !TaskNativePending(step)) CloseRetiredTaskAttempt(step, detail);
            }
            bool retainsControl = state == "succeeded" &&
                (job.RetainedTravel != null && ReferenceEquals(actor.TaskTravel, job.RetainedTravel) ||
                    job.RetainedFishing != null && ReferenceEquals(actor.Fishing, job.RetainedFishing));
            if (!retainsControl && actor.TaskControlId == job.Id)
                ClearTaskControl(actor);
            job.RetainedTravel = null;
            job.RetainedFishing = null;
            PublishTask(job, true);
        }

        private void CloseRetiredTaskAttempt(TaskExecution step, string detail)
        {
            var job = step.Job;
            if (step.ReceiptIndex < 0) return;
            var prior = job.Receipts[step.ReceiptIndex];
            if (prior.State != "running" && prior.State != "waiting" && prior.State != "blocked") return;
            var result = RetainFishingEffect(step, RetainExtractionDebit(step, TaskOutcome(
                prior.Completed > 0 ? "partial" : "cancelled", step.Issued || RunsFishingCatch(step) ? detail : "未开始的动作已撤回。",
                prior.Completed, prior.Value)));
            if (step.State is TaskExtraction extraction && extraction.Processed > 0)
                result = TaskOutcome(extraction.Processed >= step.Number("amount") ? "succeeded" : "partial",
                    ExtractionReceipt(step, extraction), result.Completed);
            job.Receipts[step.ReceiptIndex] = new CompanionTaskAttempt(step.AttemptId, step.StepIndex, step.Iteration,
                step.Operation, result, step.Issued, prior.CopperSpent);
        }

        private bool TaskNativePending(TaskJob job) => job.GoalWormholePending || job.FishingPullPending ||
            TaskNativePending(job.Current) || TaskNativePending(job.RetiredExecution);

        // Submission is historical. Only the matching native owner can still
        // produce an acknowledgement, and each owner closes its own window.
        private bool TaskNativePending(TaskExecution step)
        {
            if (step?.Issued != true) return false;
            var actor = step.Actor;
            return actor.TaskWorldHand is TaskWorldHand hand && hand.Execution == step && hand.Submitted ||
                taskChestTransfers.TryGetValue(actor, out var chest) && chest.Execution == step && chest.Sent ||
                taskShimmerDrops.TryGetValue(actor, out var drop) && drop.Execution == step && drop.Submitted ||
                taskCrafts.TryGetValue(actor, out var craft) && craft.Execution == step &&
                    craft.Pending.Count > 0 && ReferenceEquals(actor.Connection, craft.Connection) ||
                anglerServiceSession == session && actor.Connection != null && !actor.Closing &&
                    anglerServiceClaims.TryGetValue(actor.Profile.Id, out var angler) && angler.Execution == step && !angler.Acknowledged ||
                pendingDuke?.Execution == step ||
                actor.Supplies.ChatTeleportPending?.Task == step || actor.Supplies.ChatFinishingOnce?.Task == step ||
                actor.FishingLine.PullAttempt == step || HasTaskRecallPending(step);
        }

        private void ChangeTask(TaskJob job, string state, string text, bool announce)
        {
            job.State = state; job.Detail = text;
            PublishTask(job, announce);
        }

        private void PublishTask(TaskJob job, bool announce)
        {
            job.View = new CompanionTaskSnapshot(job.Id, job.State, job.Title, job.Cursor, job.Steps.Count,
                job.Detail, Array.AsReadOnly(job.Receipts.ToArray()), ++job.Revision, job.GoalId);
            ObserveGoalTask(job);
            if (!announce) return;
            if (job.ChatProcess.HasValue) PublishTaskChatState(job);
            else PublishChatTaskFact(job.Identity.OwnerId, job.Identity.ProfileId, job.Title + " · " + job.Detail);
        }
    }
}
