using System;
using System.Linq;
using JueMingR.Features.Combat;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class TaskFish
        {
            internal ArrivalSearch Site;
            internal FishingActivity Activity;
            internal DukeFishing Duke;
            internal int Type, Quantity, Caught;
            internal bool Quest, FinishOnBait, FinishOnOverflow;
            internal bool MissingBait;
            internal bool FinishIfBlocked => FinishOnBait || FinishOnOverflow;
            internal Item Overflow;
            internal uint NextCapacityCheck, NextBaitCheck, ActiveFishingTicks;

            internal bool ActiveFishingExpired() => Activity.CastConfirmed && !Activity.Defending &&
                Activity.GearNotice == 0 && !Activity.AwaitingTile.HasValue && ++ActiveFishingTicks > 216000;
        }

        private CompanionTaskOutcome FishTask(TaskExecution execution)
        {
            if (IsSiteDestination(execution)) return TaskInvestigateSite(execution);
            var actor = execution.Actor;
            if (!(execution.State is TaskFish work))
            {
                if (!TryTaskArrival(execution, out var site, out var reason)) return TaskOutcome("failed", reason);
                site.NearWater = site.Side != 0;
                bool quest = execution.Flag("quest_fish");
                int fish = quest ? ActorQuestType(actor) : execution.Number("item_type");
                if (quest && fish <= 0) return TaskOutcome("failed", "队友当前没有可接的当日钓鱼任务。");
                if (CompanionHooks.FishingUnavailable != null) return TaskOutcome("failed", "当前原版钓鱼接口不可用。");
                if (!TryFishingRod(actor, -1, out _)) return TaskOutcome("failed", "队友没有可用鱼竿。");
                bool duke = execution.Operation == "summon_duke";
                DukeFishing request = null;
                if (duke)
                {
                    if (DukePresent()) return TaskOutcome("failed","世界已有猪龙鱼公爵。");
                    if (pendingDuke != null) return TaskOutcome("failed","上一条原版猪鲨召唤仍在等确认。");
                    if (!DukeCoastalColumn(site.X-20) && !DukeCoastalColumn(site.X+20))
                        return TaskOutcome("failed","目标不在猪鲨原版海岸钓线范围内。");
                    if (!TryDukeBait(actor, out int slot)) return TaskOutcome("failed","队友没有可用的松露虫。");
                    request = new DukeFishing { Execution=execution, Slot=slot, Bait=actor.Body.inventory[slot] };
                }
                else
                {
                    FishingNativeBait(actor.Body, out int bait, out _);
                    if (bait <= 0)
                    {
                        NotifyMissingTaskBait(execution);
                        return FinishFishingOn(execution, "bait") ?
                            TaskOutcome("succeeded", "队友现无可用鱼饵，已按委托结束钓鱼，实际渔获 " +
                                FishingDisplayCount(execution, 0) + " 件。", 0, "0") :
                            TaskOutcome(FishingDisplayCount(execution, 0) > 0 ? "waiting" : "failed", "队友没有可用鱼饵。", reason: "fishing_bait");
                    }
                    execution.FishingBaitNotice = false;
                }
                work = new TaskFish { Site = site, Type = fish, Quest = quest, Quantity = execution.Number("quantity", quest ? 1 : 0) };
                work.Duke = request;
                work.FinishOnBait = FinishFishingOn(execution, "bait");
                work.FinishOnOverflow = FinishFishingOn(execution, "inventory");
                execution.State = work;
                if (actor.Fishing != null) EndFishingActivity(actor);
                SetTaskTravel(actor, null);
                actor.TaskControlId = execution.Job.Id;
            }
            if (work.Activity == null)
            {
                bool frozenHere = execution.Text("destination", "here") == "here" && execution.Anchor.Valid;
                FishingAnchor anchor;
                if (frozenHere && actor.TaskTravel == null && FishingAlreadyAtSendPoint(actor, execution.Anchor))
                {
                    var job = execution.Job;
                    // The send point is already occupied. Its local shortcut
                    // cannot satisfy mandatory transport for this job.
                    if (job.TravelMethod == CompanionTravelMethod.RequirePylon &&
                        !actor.Behavior.Navigator.HasTaskPylonReceipt(job.Id, job.SourcePylon, job.DestinationPylon))
                        return TaskOutcome("failed", "队友已在指定钓位，没有可用晶塔完成的路段。这次没有开始钓鱼。",
                            reason: "travel_finished");
                    anchor = execution.Anchor;
                }
                else
                {
                    // Reach a stand at the frozen destination through the
                    // Task's travel policy before local fishing takes over.
                    RotateTaskFooting(actor, work.Site);
                    if (actor.TaskTravel == null)
                    {
                        if (!FindTaskFooting(actor, work.Site, out var point, out bool exhausted))
                            return exhausted ? TaskOutcome("failed", "已知通路无法抵达目标附近的可用钓位。", reason: "route_unreachable") :
                                TaskFootingWait(work.Site);
                        SetTaskTravel(actor, new TaskTravel { Feet = point, Name = work.Site.Name });
                    }
                    if (!actor.TaskTravel.Arrived || actor.TaskTravel.Temporary)
                        return TaskTravelProgress(actor, "正在接近钓位。");
                    anchor = frozenHere ? execution.Anchor : new FishingAnchor(actor.TaskTravel.Feet, actor.Body.gravDir);
                }
                if (actor.Fishing != null) EndFishingActivity(actor);
                SetTaskTravel(actor, null);
                actor.TaskControlId = execution.Job.Id;
                work.Activity = BeginFishingActivity(actor, anchor);
                work.Activity.OwnerTaskId = execution.Job.Id;
                work.Activity.Duke = work.Duke;
                if (work.Duke != null) dukeFishingActors++;
                if (execution.Flag("notify_no_bait"))
                    work.Activity.ChatNeedsBait = () => NotifyMissingTaskBait(execution);
            }
            if (!ReferenceEquals(actor.Fishing, work.Activity))
                return TaskOutcome("cancelled", "原钓鱼活动已结束。", work.Caught);
            if (work.Duke != null) return ReadDukeFishing(execution,work.Duke);
            if (work.Quest && ActorQuestType(actor) != work.Type)
            {
                EndFishingActivity(actor);
                return TaskOutcome(work.Caught > 0 ? "partial" : "failed", "当日任务鱼或交付资格已变化。", work.Caught);
            }
            if (work.Quantity > 0 && work.Caught >= work.Quantity)
            {
                actor.TaskLastFeet = work.Activity.FeetGoal;
                EndFishingActivity(actor);
                return TaskOutcome("succeeded", "实际取得所需渔获 " + FishingDisplayCount(execution, work.Caught) + " 件。", work.Caught,
                    work.Type > 0 ? work.Type.ToString() : null);
            }
            if (work.Quantity == 0 && !work.FinishIfBlocked && work.Activity.CastConfirmed)
            {
                actor.TaskLastFeet = work.Activity.FeetGoal;
                execution.Job.KeepControl = execution.StepIndex == execution.Job.Steps.Count - 1;
                return TaskOutcome("succeeded", "浮漂已进入可用水域，队友会继续钓鱼。", 0, work.Site.Reference);
            }
            // The hand cannot report fresh gear while an old line is still
            // being retired. Sample native bait independently at a bounded
            // rate so the task continues to publish its real partial count.
            uint now = Main.GameUpdateCount;
            if (unchecked((int)(now - work.NextBaitCheck)) >= 0)
            {
                work.NextBaitCheck = now + 12;
                FishingNativeBait(actor.Body, out int availableBait, out _);
                work.MissingBait = availableBait <= 0;
            }
            if (work.FinishOnOverflow && work.Overflow != null || work.FinishOnBait && work.MissingBait)
            {
                string blocker = work.FinishOnOverflow && work.Overflow != null ? "主背包无法承接实际渔获" : "鱼饵已用完";
                actor.TaskLastFeet = work.Activity.FeetGoal;
                EndFishingActivity(actor);
                return TaskOutcome("succeeded",blocker + "，已按委托结束钓鱼，实际渔获 " + FishingDisplayCount(execution, work.Caught) + " 件。",
                    work.Caught,work.Caught.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            if (work.MissingBait)
            {
                NotifyMissingTaskBait(execution);
                return TaskOutcome("waiting", "队友没有可用鱼饵。已实际取得 " + FishingDisplayCount(execution, work.Caught) + " 件渔获。",
                    work.Caught, reason: "fishing_bait");
            }
            execution.FishingBaitNotice = false;
            if (TaskFishCapacityBlocked(actor, work))
                return TaskOutcome("waiting","已钓到目标鱼，但主背包暂时放不下。清出空间后继续。",work.Caught);
            if (work.ActiveFishingExpired())
            {
                EndFishingActivity(actor);
                return TaskOutcome(work.Caught > 0 ? "partial" : "failed", "在实际钓鱼时间内未取得足够渔获。", work.Caught);
            }
            return TaskOutcome(work.Activity.Defending || work.Activity.GearNotice != 0 || work.Activity.AwaitingTile.HasValue ?
                "waiting" : "running", (work.Activity.Status ?? "正在前往钓位") +
                (work.Quantity == 0 ? "" : "，渔获 " + FishingDisplayCount(execution, work.Caught) + "/" +
                    FishingDisplayCount(execution, work.Quantity)), work.Caught);
        }

        private static bool FishingAlreadyAtSendPoint(Actor actor, FishingAnchor anchor)
        {
            var body = actor.Body;
            if (body.gravDir != anchor.Gravity) return false;
            if (anchor.Seat is Point seat && SameFishingSeat(body, seat)) return true;
            var feet = CompanionNativeContact.Feet(body);
            return CompanionMotionAction.Near(feet, anchor.Feet, 14f, 16f) &&
                Math.Abs(body.velocity.X) <= 1.5f && Math.Abs(body.velocity.Y) <= 1f &&
                !body.pulley && body.grappling[0] < 0 && CompanionNativeContact.ObservedSupport(body) &&
                CompanionGroundRun.ConnectGroundTarget(body, anchor.Feet);
        }

        private static bool FinishFishingOn(TaskExecution execution, string kind)
        {
            string requested = execution.Text("finish_when");
            return execution.Flag("finish_if_blocked") && (requested == null || requested == "either" || requested == kind);
        }

        private void CancelFishingTask(TaskExecution execution)
        {
            if (execution.State is SiteWork) { CancelSiteTask(execution); return; }
            if (execution.State is TaskFish work && work.Activity != null && ReferenceEquals(execution.Actor.Fishing, work.Activity))
                EndFishingActivity(execution.Actor);
            if (execution.Actor.TaskControlId == execution.Job.Id) SetTaskTravel(execution.Actor, null);
        }

        private static TaskExecution CurrentFishingExecution(Actor actor)
        {
            var activity = actor.Fishing;
            if (activity == null) return null;
            var current = actor.TaskWork?.Current;
            if (ReferenceEquals(ExecutionFish(current)?.Activity, activity)) return current;
            var continuing = actor.ContinuousSiteFishing;
            return ReferenceEquals(ExecutionFish(continuing)?.Activity, activity) ? continuing : null;
        }

        private static TaskFish ExecutionFish(TaskExecution execution) => execution?.State is SiteWork site ?
            site.Fish : execution?.State as TaskFish;

        private static bool RunsFishingCatch(TaskExecution execution) => execution != null &&
            (execution.Operation == "fish_at" ||
                execution.Operation == "investigate_site" && execution.Text("finish") == "fish");

        private static int NativeFishingCount(TaskExecution execution) => execution?.State is SiteWork site
            ? site.Caught + (site.Fish?.Caught ?? 0)
            : (execution?.State as TaskFish)?.Caught ?? 0;

        private static int CarriedFishingCount(TaskJob job, int step, int iteration) =>
            iteration == 0 && job.FishingCarryStep == step ? job.FishingCarry : 0;

        private static int FishingDisplayCount(TaskExecution execution, int count) =>
            CarriedFishingCount(execution.Job, execution.StepIndex, execution.Iteration) + count;

        private static bool IsFishingReceipt(CompanionTaskAttempt receipt, TaskJob job) =>
            receipt.Operation == "fish_at" || receipt.Operation == "investigate_site" &&
                receipt.StepIndex < job.Steps.Count && StepText(job.Steps[receipt.StepIndex].Arguments, "finish") == "fish";

        private void CarryGoalFishingProgress(TaskJob previous, Guid replacementId)
        {
            if (previous.GoalId == Guid.Empty || previous.Cursor >= previous.Steps.Count ||
                !taskLedger.TryGetValue(replacementId, out var replacement) || replacement.GoalId != previous.GoalId) return;
            var taken = previous.Receipts.LastOrDefault(row => row.StepIndex == previous.Cursor && row.Iteration == previous.Iteration);
            if (taken?.Completed > 0 && IsFishingReceipt(taken, previous))
            {
                var priorStep = previous.Steps[previous.Cursor];
                var arguments = priorStep.Each.Count == 0 ? priorStep.Arguments :
                    MergeTaskArguments(priorStep.Arguments, priorStep.Each[previous.Iteration]);
                if (!arguments.TryGetValue("quantity", out var requested) || !(requested is int quantity) || quantity <= 0) return;
                int remaining = quantity - taken.Completed + CarriedFishingCount(previous, previous.Cursor, previous.Iteration);
                if (remaining <= 0) return;
                arguments.TryGetValue("item_type", out var species);
                int? output = NativeGoalSlot(previous, previous.Cursor);
                bool mapped = previous.GoalOutputMap != null || replacement.GoalOutputMap != null;
                for (int i = 0; i < replacement.Steps.Count; i++)
                {
                    var candidate = replacement.Steps[i];
                    if (!RunsSiteFishing(candidate) || mapped && output != NativeGoalSlot(replacement, i)) continue;
                    candidate.Arguments.TryGetValue("item_type", out var newSpecies);
                    if (Equals(species, newSpecies) && candidate.Arguments.TryGetValue("quantity", out var outstanding) &&
                        Equals(remaining, outstanding))
                    {
                        // The admitted replacement already asks for the
                        // remainder. Old effects carry into its receipt.
                        replacement.FishingCarry = taken.Completed;
                        replacement.FishingCarryStep = i;
                    }
                    // An unmatched first catch in an unmapped plan cannot
                    // lend its receipts to a later independent commission.
                    return;
                }
            }
        }

        private static CompanionTaskOutcome RetainFishingEffect(TaskExecution execution, CompanionTaskOutcome outcome)
        {
            if (!RunsFishingCatch(execution)) return outcome;
            var job = execution.Job;
            int prior = execution.ReceiptIndex < 0 ? 0 : job.Receipts[execution.ReceiptIndex].Completed;
            int cumulative = CarriedFishingCount(job, execution.StepIndex, execution.Iteration) + NativeFishingCount(execution);
            return TaskOutcome(outcome.State, outcome.Detail, Math.Max(prior, cumulative), outcome.Value, outcome.Reason,
                outcome.ObservationEvidence);
        }

        private static string FishingConclusion(TaskExecution execution, string detail)
        {
            if (!RunsFishingCatch(execution)) return detail;
            int caught = CarriedFishingCount(execution.Job, execution.StepIndex, execution.Iteration) + NativeFishingCount(execution);
            return caught > 0 ? detail + " 此次委托已实际取得 " + caught + " 件渔获。" : detail;
        }

        private bool ConfirmFinishedFishingAtRetirement(Actor actor)
        {
            var execution = actor.TaskWork?.Current;
            var fishing = ExecutionFish(execution);
            if (!RunsFishingCatch(execution) || fishing == null || execution.Number("quantity") <= 0 ||
                NativeFishingCount(execution) < execution.Number("quantity"))
                return false;
            EndFishingActivity(actor);
            SettleTaskStep(execution, TaskOutcome("succeeded", FishingConclusion(execution, "已完成指定渔获。"),
                value: fishing.Type > 0 ? fishing.Type.ToString(System.Globalization.CultureInfo.InvariantCulture) : null));
            return true;
        }

        internal static void ReadAcceptedFishingProduct(FishingGrant grant)
        {
            if (grant.BeforeTaskInventory >= 0)
                grant.Accepted = Math.Max(0, CountTaskInventory(grant.Actor, grant.Type) - grant.BeforeTaskInventory);
        }

        private void RecordTaskCatch(FishingGrant grant)
        {
            var execution = grant.Attempt;
            if (execution == null) return;
            var actor = grant.Actor;
            // The grant captures both the attempt and its activity-local
            // tally at native entry. A later handoff cannot claim this fish.
            var work = grant.AttemptTally;
            work.Caught += grant.Accepted;
            if (execution.State is SiteWork site && !ReferenceEquals(site.Fish, work))
                site.Caught += grant.Accepted;
            if (!ReferenceEquals(CurrentFishingExecution(actor), execution) || !ReferenceEquals(actor.Fishing, work.Activity))
            {
                if (grant.Accepted > 0 && execution.ReceiptIndex >= 0)
                {
                    var prior = execution.Job.Receipts[execution.ReceiptIndex];
                    execution.Settle(TaskOutcome(prior.State, FishingConclusion(execution, "已核对迟到的原版渔获。"),
                        value: prior.Value, reason: prior.Reason));
                }
                return;
            }
            if (grant.Accepted > 0 && ReferenceEquals(actor.ContinuousSiteFishing, execution) && execution.ReceiptIndex >= 0)
            {
                var job = execution.Job;
                var prior = job.Receipts[execution.ReceiptIndex];
                var detail = TaskOutcome(prior.State, prior.Detail, value: prior.Value, reason: prior.Reason);
                job.Receipts[execution.ReceiptIndex] = new CompanionTaskAttempt(execution.AttemptId, execution.StepIndex,
                    execution.Iteration, execution.Operation, RetainFishingEffect(execution, detail));
                PublishTask(job, false);
            }
            var overflow = grant.Overflow;
            if (overflow == null || work.Overflow != null ||
                (work.Quantity == 0 ? !work.FinishIfBlocked : work.Caught >= work.Quantity)) return;
            work.Overflow = overflow;
            work.NextCapacityCheck = Main.GameUpdateCount+30;
            string message = actor.Body.name + "已经钓到目标鱼，主背包暂时放不下。";
            NotifyTaskFishing(actor.Profile.OwnerId,actor.Profile.Id,message);
        }

        private void NotifyTaskFishing(Guid ownerId,Guid profileId,string message)
        {
            Main.NewText(message);
            PublishChatTaskFact(ownerId,profileId,message);
        }

        private void NotifyMissingTaskBait(TaskExecution execution)
        {
            if (!execution.Flag("notify_no_bait") || execution.FishingBaitNotice) return;
            execution.FishingBaitNotice = true;
            var actor = execution.Actor;
            NotifyTaskFishing(actor.Profile.OwnerId, actor.Profile.Id, actor.Body.name + "缺少可用鱼饵。");
        }

        private static TaskFish CurrentTaskFish(Actor actor) => ExecutionFish(CurrentFishingExecution(actor));

        private static bool TaskFishingCapacityBlocked(Actor actor) => CurrentTaskFish(actor) is TaskFish work &&
            ReferenceEquals(work.Activity,actor.Fishing) && work.Overflow != null;

        private static bool TaskFishCapacityBlocked(Actor actor, TaskFish work)
        {
            if (work.Overflow == null) return false;
            if (unchecked((int)(Main.GameUpdateCount - work.NextCapacityCheck)) < 0) return true;
            work.NextCapacityCheck = Main.GameUpdateCount + 30;
            for (int i = 0; i < CompanionBehavior.MainInventorySlots; i++)
            {
                if (!actor.Body.CanItemSlotAcceptPickup(actor.Body.inventory[i], work.Overflow)) continue;
                work.Overflow = null;
                return false;
            }
            return true;
        }

        private CompanionTaskOutcome AttackTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            var body = actor.Body;
            if (!(execution.State is TaskCombat intent))
            {
                var target = ReadTaskNpc(execution.Text("target"));
                if (target == null || target.friendly || target.townNPC ||
                    NPCID.Sets.IsTownPet[target.type] || NPCID.Sets.CountsAsCritter[target.type])
                    return TaskOutcome("failed", "未找到仍然有效的敌对 NPC。");
                if (actor.Fishing != null) EndFishingActivity(actor);
                float leash = execution.Number("leash_tiles", 24) * 16f;
                if (Vector2.DistanceSquared(body.Center, target.Center) > leash * leash)
                    return TaskOutcome("failed", "指定敌人已超出授权追击范围。");
                intent = new TaskCombat { Target = target, Generation = target.generation, Center = body.Center, Radius = leash };
                execution.State = intent;
                // An ordinary attack order can narrow targeting while its
                // receiver is invulnerable. An existing cease-fire waits.
                if (actor.TaskCeaseFire == null) TakeTaskCombat(actor, intent);
            }
            var npc = intent.Target;
            if (!ReferenceEquals(TaskNpcTable?[npc.whoAmI], npc) || npc.generation != intent.Generation)
            { CancelCombatTask(execution); return TaskOutcome("unconfirmed", "目标实例已更换，无法确认先前敌人的结局。"); }
            if (npc.life <= 0)
            { CancelCombatTask(execution); return TaskOutcome("succeeded", "已观察到指定敌人被击败。", 1); }
            if (!npc.active)
            { CancelCombatTask(execution); return TaskOutcome("unconfirmed", "目标已离开观察范围，未确认击败。"); }
            if (Vector2.DistanceSquared(intent.Center, npc.Center + npc.netOffset) > intent.Radius * intent.Radius ||
                Main.GameUpdateCount - execution.StartedAt > 36000)
            { CancelCombatTask(execution); return TaskOutcome("failed", "目标超出追击范围或本次交战已超时，队友停止追击。"); }
            if (!TaskNpcObserved(npc)) return TaskOutcome("waiting", "正在等待目标的有效观察。");
            if (!CombatSelection.Receives(npc, false) || !ObservedNpcCombatReady(npc))
                return TaskOutcome("waiting", "正在等待目标进入可受击阶段。");
            if (!ReferenceEquals(actor.TaskCombat, intent)) TakeTaskCombat(actor, intent);
            return TaskOutcome("running", "正在交战：" + npc.FullName);
        }

        private CompanionTaskOutcome GuardTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            bool guardOwner = execution.Text("destination") == "owner";
            Vector2 point;
            if (guardOwner)
            {
                if (owner?.active != true || owner.dead) return TaskOutcome("failed", "当前玩家无法作为保护目标。");
                point = owner.Center;
            }
            else
            {
                if (!(execution.State is ArrivalSearch area))
                {
                    if (!TryTaskArrival(execution,out area,out var error)) return TaskOutcome("failed",error);
                    execution.State = area;
                    if (actor.Fishing != null) EndFishingActivity(actor);
                    SetTaskTravel(actor, null);
                    actor.TaskControlId = execution.Job.Id;
                }
                RotateTaskFooting(actor, area);
                if (actor.TaskTravel == null)
                {
                    if (!FindTaskFooting(actor, area, out point, out bool exhausted))
                        return exhausted ? TaskOutcome("failed", "已知通路无法抵达目标附近的守卫位置。", reason: "route_unreachable") :
                            TaskFootingWait(area);
                    SetTaskTravel(actor, new TaskTravel { Feet = point, Name = "守卫指定地点" });
                }
                if (!actor.TaskTravel.Arrived || actor.TaskTravel.Temporary)
                    return TaskTravelProgress(actor, "正在前往守卫位置。");
                point = actor.TaskTravel.Feet;
            }
            if (actor.Fishing != null) EndFishingActivity(actor);
            actor.TaskControlId = execution.Job.Id;
            execution.Job.KeepControl = true;
            TakeTaskCombat(actor, new TaskCombat
                { GuardOwner = guardOwner, Center = point, Radius = execution.Number("leash_tiles", 18) * 16f });
            SetTaskTravel(actor, new TaskTravel { Feet = point, FollowOwner = guardOwner, Arrived = !guardOwner, Name = guardOwner ? "保护主人" : "守卫指定地点" });
            return TaskOutcome("succeeded", guardOwner ? "已开始保护主人。" : "已到达并开始守卫指定地点。");
        }

        private CompanionTaskOutcome HoldFireTask(TaskExecution execution)
        {
            var actor = execution.Actor;
            actor.TaskCeaseFire = execution.Job;
            actor.TaskCombat = null;
            actor.Combat.Reset();
            return TaskOutcome("succeeded", "已停止主动出手，正常避险与补给继续。");
        }

        private static void TakeTaskCombat(Actor actor, TaskCombat intent)
        {
            // A successful guard is a persistent controller in its own right.
            // A named target must still get a real native weapon start.
            if (intent.Target == null && actor.TaskCeaseFire != null && ReferenceEquals(actor.TaskCeaseFire, actor.TaskWork))
                actor.TaskCeaseFire = null;
            actor.TaskCombat = intent;
            actor.Combat.Reset();
        }

        private void CancelCombatTask(TaskExecution execution)
        {
            if (!ReferenceEquals(execution.Actor.TaskCombat, execution.State)) return;
            execution.Actor.TaskCombat = null;
            execution.Actor.Combat.Reset();
        }

        private bool TaskAllowsTarget(Actor actor, NPC npc, int generation)
        {
            var intent = actor.TaskCombat;
            if (actor.TaskCeaseFire != null && !PreparesCeaseFireTakeover(actor)) return false;
            if (intent == null) return true;
            if (intent.HoldFire) return false;
            if (intent.Target != null && (!ReferenceEquals(intent.Target, npc) || intent.Generation != generation)) return false;
            if (intent.GuardOwner && (owner?.active != true || owner.dead)) return false;
            var center = intent.GuardOwner ? owner.Center : intent.Center;
            return Vector2.DistanceSquared(center, npc.Center + npc.netOffset) <= intent.Radius * intent.Radius;
        }

        partial void ArmLacewingEventCombat(Actor actor,NPC target,ref TaskCombat intent)
        {
            if (target?.type != NPCID.EmpressButterfly || !TaskNpcObserved(target) || !SupplyActorReady(actor) ||
                target.life<=0 || target.dontTakeDamage || target.immortal) return;
            intent = new TaskCombat { Target=target,Generation=target.generation,Center=actor.Body.Center,Radius=28f*16f,LacewingEvent=true };
            TakeTaskCombat(actor, intent);
        }

        private static bool TaskLacewingTarget(Actor actor,NPC target,int generation) => target.type == NPCID.EmpressButterfly &&
            actor.TaskCombat?.LacewingEvent == true && ReferenceEquals(actor.TaskCombat.Target,target) && actor.TaskCombat.Generation==generation &&
            target.active && target.life>0 && !target.dontTakeDamage && !target.immortal;

        private static bool TaskAttackEnabled(Actor actor) => actor.TaskCeaseFire == null &&
            (actor.TaskCombat == null ? actor.TaskWork?.Current?.Operation != "clear_area" && actor.Preferences.AttackEnabled :
                !actor.TaskCombat.HoldFire);

        private static bool PreparesCeaseFireTakeover(Actor actor) => actor.TaskCeaseFire != null &&
            ReferenceEquals(actor.TaskCeaseFire, actor.TaskWork) && actor.TaskWork.Current != null &&
            !actor.TaskWork.Paused && actor.TaskCombat?.Target != null && !actor.TaskCombat.HoldFire;

        private static void ConfirmCeaseFireTakeover(Actor actor)
        {
            if (!PreparesCeaseFireTakeover(actor) || actor.Body.dead || !actor.Body.ItemAnimationJustStarted) return;
            var shot = actor.Combat.Armed;
            var target = actor.TaskCombat;
            // Only the exact authorized receiver's real ItemCheck start can
            // consume this hold. Target setup, a blocked hand or no ammo cannot.
            if (shot.Weapon != null && shot.SameWeapon(actor.Body) && ReferenceEquals(shot.Target, target.Target) &&
                shot.TargetGeneration == target.Generation)
                actor.TaskCeaseFire = null;
        }

        private CompanionTaskOutcome RecallTask(TaskExecution execution)
        {
            if (!execution.Beginning) return TaskOutcome("waiting", "正在等待原版召回结果。");
            TryRecall(execution.Actor.Profile.Id, automatic: false, chatResult: (state, message, waitingForNative) =>
            {
                if (state == "running" || state == "succeeded" || state == "unconfirmed") execution.MarkSubmitted();
                execution.Settle(TaskOutcome(state == "running" ? "waiting" : state, message));
            }, task: execution);
            return TaskOutcome("waiting", "已交由原版召回事务处理。");
        }
    }
}
