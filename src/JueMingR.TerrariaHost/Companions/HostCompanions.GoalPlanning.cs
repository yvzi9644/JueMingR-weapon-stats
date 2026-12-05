using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using JueMingR.Features.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static bool WormholeStep(CompanionTaskStep step)
        {
            if (step.Operation == "recall_to_owner") return true;
            if (step.Operation != "use_item") return false;
            step.Arguments.TryGetValue("item_type", out var common);
            return step.Each.Count == 0 ? IsPotion(common) :
                step.Each.Any(binding => IsPotion(binding.TryGetValue("item_type", out var item) ? item : common));

            bool IsPotion(object value) => value is int type && type == ItemID.WormholePotion;
        }

        private bool WormholeForbiddenForGoal(Actor actor) =>
            actor.TaskWork?.Active == true && actor.TaskWork.ForbidWormhole ||
            chats.TryGetValue((actor.Profile.OwnerId, actor.Profile.Id), out var chat) &&
                chat.Goal?.ForbidWormhole == true && HasLiveGoal(chat);

        private static bool FinishesWithReturn(string finish) => finish == "return" || finish == "return_and_stay";

        private bool HasUnsettledResource(TaskJob job) => TaskNativePending(job);

        private bool OverlapsUnsettledResource(TaskJob job, IReadOnlyList<CompanionTaskStep> proposed)
        {
            bool SameEffect(CompanionTaskStep old, CompanionTaskStep next)
            {
                if (old.Operation == "return_to_spawn" || next.Operation == "return_to_spawn")
                    return (old.Operation == "return_to_spawn" || old.Operation == "use_item") &&
                        (next.Operation == "return_to_spawn" || next.Operation == "use_item");
                if (old.Operation != next.Operation) return SharesFunds(old.Operation) && SharesFunds(next.Operation);
                if (old.Operation != "use_item") return true;
                return old.Arguments.TryGetValue("item_type", out var type) &&
                    next.Arguments.TryGetValue("item_type", out var other) && Equals(type, other);
            }
            bool SharesFunds(string operation) => operation == "buy_item" || operation == "reforge_item" || operation == "nurse_heal";
            return job.GoalWormholePending && proposed.Any(step => WormholeStep(step) || CanChangeTravel(step)) ||
                job.FishingPullPending && proposed.Any(RunsSiteFishing) ||
                Overlaps(job.Current) || Overlaps(job.RetiredExecution);

            bool Overlaps(TaskExecution execution) => TaskNativePending(execution) &&
                proposed.Any(step => SameEffect(job.Steps[execution.StepIndex], step));
        }

        private bool TryReadSiteStaySegment(IReadOnlyList<CompanionTaskStep> steps, int start, out int end)
        {
            end = start;
            if (start >= steps.Count) return false;
            var work = steps[start];
            if (work.Repeat != 1 || work.Each.Count != 0) return false;
            if (work.Operation == "investigate_site" && StepText(work.Arguments, "finish") == "stay")
            { end = start + 1; return true; }
            if (work.Operation != "move_to" || work.Condition != null ||
                !IsSiteDestination(StepText(work.Arguments, "destination"), StepText(work.Arguments, "reference"))) return false;
            int next = start + 1;
            while (next < steps.Count && IsGoalObservation(steps[next])) next++;
            if (next == steps.Count || steps[next].Operation != "stand_by" || !SimpleFinish(steps[next])) return false;
            end = next + 1;
            return true;
        }

        private bool TryReadSiteStaySpec(Actor actor, FishingAnchor anchor, CompanionTaskStep work,
            out SiteSpec spec, out SiteWitness witness, out string reference)
        {
            bool move = work.Operation == "move_to";
            var args = work.Arguments;
            reference = StepText(args, move ? "reference" : "site");
            spec = default;
            witness = null;
            if (reference != null || move)
            {
                if (!TryResolveSite(reference, actor, out witness) || witness.Spec.Purpose != "stand" ||
                    !ActualSiteResource(witness.Candidate.Point, witness.Spec, false)) return false;
                spec = witness.Spec;
                if (move) return true;
                return TryChatSite(reference, actor, anchor, StepText(args, "biome"), StepText(args, "liquid"),
                    StepText(args, "purpose") ?? "observe", StepText(args, "relative_to"), StepText(args, "reference"),
                    ChatSiteRadius(args), args.TryGetValue("ore_type", out var ore) && ore is int material ? material : -1);
            }
            return !UsesStepReference(work) && TrySiteSpec(actor, anchor, StepText(args, "biome"), StepText(args, "liquid"),
                StepText(args, "purpose"), StepText(args, "relative_to"), StepText(args, "reference"),
                ChatSiteRadius(args), out spec, args.TryGetValue("ore_type", out var raw) && raw is int type ? type : -1) &&
                spec.Purpose == "stand" && (spec.Biome != null || spec.NeedsResource || spec.Reference != null);
        }

        private bool TryBindSiteStaySegment(ChatRun run, CompanionTaskStep work, int start,
            out ChatGoal goal, out int used, out string denial, out string code)
        {
            goal = null;
            used = 0;
            code = "site_standby";
            if (run.Semantics?.Act != "commission" || run.StartingControlEpoch != run.Conversation.ControlEpoch ||
                !actors.TryGetValue(run.Boundary.Profile, out var actor))
            { denial = "需要本条消息仍有效的地点和留守委托。"; return false; }
            if (!TryReadSiteStaySpec(actor, run.Anchor, work, out var spec, out var witness, out string reference) ||
                reference != null && !ChatSiteReferenceDelivered(run, reference))
            {
                code = "site_witness";
                denial = "请先查询本条委托的现场，并保留查到的可站立用途、地点凭据和范围。";
                return false;
            }

            string biome = spec.Biome;
            string liquid = spec.Liquid == 0 ? "water" : spec.Liquid == 1 ? "lava" : spec.Liquid == 2 ? "honey" :
                spec.Liquid == 3 ? "shimmer" : null;
            var primary = run.Semantics.Effects[start];
            var authority = primary.SourceAuthority ?? run.Authority;
            string checkedBiome = biome, checkedLiquid = liquid;
            if (!ResolvePlayerSiteConditions(run, ref checkedBiome, ref checkedLiquid, out denial, fishing: false, grant: primary))
                return false;
            if (checkedBiome != biome || checkedLiquid != liquid ||
                authority.LocalSearchRadius is int radius && spec.Radius != radius ||
                ExplicitSiteOrigin(authority.GameRequestText) is string origin && spec.Around != origin)
            { denial = "地点凭据须保留玩家指定的地点条件、参照点和范围。"; return false; }

            if (!TrySiteExpansion(run.Semantics.Effects, start, "stay", null,
                    run.RequiresSiteStandby || authority.DescribesNativeSite(), out int end, Matches,
                    authority.DescribesNativeSite() ? null : (Func<PlayerEffect, bool>)NamesLocation, work.Condition))
            { denial = "已封存的委托须同时允许抵达这个地点和在那里留守。"; return false; }

            string subject = StepText(primary.Scope, "subject") ??
                (end > start + 1 ? StepText(run.Semantics.Effects[start + 1].Scope, "subject") : null) ??
                witness?.Candidate.Name ?? "现场地点";
            goal = new ChatGoal
            {
                Boundary = run.Boundary, Anchor = run.Anchor, MessageId = run.Id, RawEvidence = run.PlayerText,
                Subject = subject, Action = "stay", Biome = biome, Liquid = liquid, RelativeTo = spec.Around, Reference = spec.Reference,
                Radius = spec.Radius, Ore = spec.Ore, Permission = run.Authority, PlayerPermission = run.Semantics,
                ForbidWormhole = run.Authority.ForbidsWormhole,
                SiteObservation = reference == null ? null : run.SiteLookups[reference], ChosenSite = reference
            };
            used = end - start;
            denial = null;
            return true;

            bool NamesLocation(PlayerEffect grant) => NamesSiteSelector(grant.Scope) ||
                grant.Scope.ContainsKey("reference") || grant.Scope.ContainsKey("subject");

            bool Matches(PlayerEffect grant)
            {
                var facts = new Dictionary<string, object>
                {
                    ["biome"] = biome, ["liquid"] = liquid, ["radius"] = spec.Radius,
                    ["relative_to"] = spec.Around, ["purpose"] = spec.Purpose, ["destination"] = "site",
                    ["quantity"] = 0, ["item_type"] = 0
                };
                return grant.Scope.All(pair =>
                {
                    switch (pair.Key)
                    {
                        case "finish": return true;
                        case "reference": return Equals(pair.Value, reference) || Equals(pair.Value, spec.Reference);
                        case "subject":
                            if (!(pair.Value is string label) || !run.Authority.ContainsRaw(label)) return false;
                            string named = spec.Around == "reference" ? spec.Reference : witness?.Candidate?.Memory;
                            if (named != null && ExactChatDestination(named, label)) return true;
                            bool descriptive = NamedChatLiquid(label) != null || SiteBiomes.Any(row => NamesBiome(label, row)) ||
                                NamesSiteSelector(grant.Scope) || label == StepText(primary.Scope, "subject") && NamesSiteSelector(primary.Scope);
                            return descriptive && MatchesExplicitSite(label, biome, liquid, false) &&
                                !ExactChatDestinations(label, run.Anchor).Any();
                        default: return facts.TryGetValue(pair.Key, out var actual) && Equals(actual, pair.Value);
                    }
                });
            }
        }

        private bool AllowedSitePlan(ChatRun run, ChatGoal goal, IReadOnlyList<CompanionTaskStep> steps, bool localSkill)
        {
            if (goal.Cancelled || !SameGoalWorld(goal.Boundary, run.Boundary) || goal.Boundary.Activation != run.Boundary.Activation ||
                goal.Action == "observe" || steps.Any(step => step.Condition != null || step.Each.Count != 0 || step.Repeat != 1))
                return false;
            // Read-only observations may establish the next candidate.
            // Compare only the actions that change the work or its finish.
            if (!steps.Any(UsesStepReference))
                steps = steps.Where((step, index) => !IsGoalObservation(step) &&
                    !IsAuxiliaryApproach(steps, index, goal.PlayerPermission)).ToArray();
            if (run.ResumeGoal == null && goal.RevisionTaskId != Guid.Empty &&
                (!actors.TryGetValue(run.Boundary.Profile, out var actor) ||
                 !(goal.Action == "return" ? ReturnTaskCurrent(actor, goal.RevisionTaskId) : RevisionTaskCurrent(actor, goal.RevisionTaskId))))
                return false;
            if (goal.Action == "return")
                return steps.Count == 1 && ReturnsToOwnerStep(steps[0]);
            if (!MatchesRequestedStandby(run, goal, goal.Action, goal.Finish) ||
                run.Authority.RequestsCoastalQuestFishing && (!goal.QuestFish || goal.Action != "fish" || goal.Coast != run.Authority.QuestFishingOcean))
                return false;
            if (goal.ForbidWormhole && steps.Any(WormholeStep)) return false;

            int end = steps.Count;
            if (goal.Finish == "return_and_stay" && (end < 3 || steps[--end].Operation != "stand_by")) return false;
            if (FinishesWithReturn(goal.Finish) && (end < 2 || !ReturnsToOwnerStep(steps[--end]))) return false;
            bool siteStandby = IsSiteStandby(goal.Action, goal.Finish);
            bool separateHold = (siteStandby || goal.Finish == "stay") && end > 1 && steps[end - 1].Operation == "stand_by";
            if (separateHold) end--;
            else if (!siteStandby && goal.Finish == "stay" || siteStandby && goal.Coast != null) return false;
            // The local expansion resolves and revalidates references before
            // calling common admission. Explicit plans must carry the same scope.
            if (localSkill) return end == 1;
            if (end != 1) return false;
            var work = steps[0];
            string destination = StepText(work.Arguments, "destination");
            string reference = StepText(work.Arguments, "reference");
            if (goal.Coast != null)
                return destination == goal.Coast && reference == null && SiteOperationMatches(goal, work);
            if (work.Operation == "investigate_site")
            {
                if (!SameChatSiteSelectors(run, work, goal)) return false;
                var site = StepText(work.Arguments, "site");
                if (goal.ChosenSite != null ? site != goal.ChosenSite :
                    site != null && (!actors.TryGetValue(run.Boundary.Profile, out var siteActor) ||
                        !TryChatSite(site, siteActor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo, goal.Reference, goal.Radius, goal.Ore))) return false;
                string finish = StepText(work.Arguments, "finish");
                return (siteStandby ? separateHold ? finish == "arrive" || finish == "survey" && goal.FromProposal : finish == "stay" :
                    finish == goal.Action)
                    && SiteQuantityMatches(goal, work);
            }
            if (siteStandby && separateHold && work.Operation == "move_to" && IsSiteDestination(destination, reference))
                return (goal.ChosenSite == null || goal.ChosenSite == reference) &&
                    actors.TryGetValue(run.Boundary.Profile, out var mover) &&
                    TryChatSite(reference, mover, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo,
                        goal.Reference, goal.Radius, goal.Ore);
            if (siteStandby && !separateHold) return false;
            if (goal.Action == "fish" && work.Operation == "fish_at" && IsSiteDestination(destination, reference))
                return (goal.ChosenSite == null || goal.ChosenSite == reference) && SiteOperationMatches(goal, work) &&
                    actors.TryGetValue(run.Boundary.Profile, out var fisher) &&
                    TryChatSite(reference, fisher, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo,
                        goal.Reference, goal.Radius, goal.Ore);
            return goal.Biome == null && goal.Liquid == null && goal.Ore < 0 &&
                (destination == "reference" || destination == "memory" && goal.PriorPlace == reference) &&
                reference != null && (goal.PriorPlace == reference || ExactChatDestination(reference, goal.Subject)) &&
                goal.Radius == 0 && SiteOperationMatches(goal, work);
        }

        private bool SameChatSiteSelectors(ChatRun run, CompanionTaskStep step, ChatGoal goal)
        {
            var args = step.Arguments;
            return NormalizeSiteBiome(StepText(args, "biome")) == goal.Biome && StepText(args, "liquid") == goal.Liquid &&
                (StepText(args, "purpose") ?? (goal.Action == "fish" ? "fish" : "observe")) == goal.Purpose &&
                ((StepText(args, "relative_to") ?? "companion") == goal.RelativeTo && ChatSiteRadius(args) == goal.Radius ||
                    goal.Action == "fish" && goal.RelativeTo == "companion" && goal.Radius == 0 &&
                    StepText(args, "relative_to") == "here" && ChatSiteRadius(args) <= CompanionFishingWater.Radius / 16 &&
                    FishingHereVerified(run, goal.Anchor, goal.Biome, goal.Liquid, ChatSiteRadius(args))) &&
                StepText(args, "reference") == goal.Reference &&
                (args.TryGetValue("ore_type", out var ore) && ore is int type ? type : -1) == goal.Ore;
        }

        private void ContinueSiteGoal(ChatCommand command, Actor actor, ChatGoal goal, string site)
        {
            var run = command.Run;
            taskLedger.TryGetValue(run.ResumeTask, out var job);
            var remaining = job == null ? null : RemainingGoalPlan(job, goal);
            if (goal.Action == null || remaining == null || remaining.Count == 0 ||
                remaining[0].Operation != "investigate_site")
            { RejectChatTool(command, "此目标须提交符合剩余要求的原版步骤。", code: "remaining_steps"); return; }
            if (goal.ChosenSite != null && site != null && site != goal.ChosenSite ||
                site != null && !TryChatSite(site, actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose,
                    goal.RelativeTo, goal.Reference, goal.Radius, goal.Ore))
            { RejectChatTool(command, "新的地点凭据与原委托条件不符。", code: "site_constraint"); return; }

            // Replace the search hint, preserving the fixed choice if the player
            // chose one and using the quantity reduced by actual item receipts.
            var work = remaining[0];
            var args = work.Arguments.ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);
            args.Remove("site");
            string target = goal.ChosenSite ?? site;
            if (target != null) args["site"] = target;
            var revised = new[] { new CompanionTaskStep(work.Operation, args, work.Repeat, work.Condition, work.Each) }
                .Concat(remaining.Skip(1)).ToArray();
            SubmitChatTask(command, TaskIdentity(run.Boundary), job.Title, revised);
        }

        private bool PreservesRemainingSite(ChatRun run, ChatGoal goal, IReadOnlyList<CompanionTaskStep> remaining,
            IReadOnlyList<CompanionTaskStep> proposed)
        {
            if (!remaining.Concat(proposed).Any(UsesStepReference))
            {
                remaining = remaining.Where(step => !IsGoalObservation(step)).ToArray();
                proposed = proposed.Where(step => !IsGoalObservation(step)).ToArray();
            }
            if (goal.Action == null || remaining.Count == 0 || proposed.Count != remaining.Count ||
                proposed[0].Operation != "investigate_site" || remaining[0].Operation != proposed[0].Operation ||
                !SameChatSiteSelectors(run, proposed[0], goal)) return false;
            string site = StepText(proposed[0].Arguments, "site");
            if (goal.ChosenSite != null && goal.ChosenSite != site ||
                site != null && (!actors.TryGetValue(run.Boundary.Profile, out var actor) ||
                    !TryChatSite(site, actor, goal.Anchor, goal.Biome, goal.Liquid, goal.Purpose, goal.RelativeTo,
                        goal.Reference, goal.Radius, goal.Ore))) return false;

            // Receipt consumers continue to address earlier settled slots.
            // An open shoreline hint is an input of the method.
            return SameNativeAttempt(WithoutHint(remaining), WithoutHint(proposed));

            IReadOnlyList<CompanionTaskStep> WithoutHint(IReadOnlyList<CompanionTaskStep> plan)
            {
                var work = plan[0];
                var args = work.Arguments.Where(field => field.Key != "site").ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);
                return new[] { new CompanionTaskStep(work.Operation, args, work.Repeat, work.Condition, work.Each) }.Concat(plan.Skip(1)).ToArray();
            }
        }

        private static bool SiteOperationMatches(ChatGoal goal, CompanionTaskStep step) => goal.Action == "fish" ?
            step.Operation == "fish_at" && SiteQuantityMatches(goal, step) &&
                    (step.Arguments.TryGetValue("quest_fish", out var quest) && Equals(quest, true)) == goal.QuestFish :
            step.Operation == "move_to";

        private static bool SiteQuantityMatches(ChatGoal goal, CompanionTaskStep step) =>
            (step.Arguments.TryGetValue("quantity", out var count) && count is int quantity ? quantity : 0) == goal.Quantity &&
            (step.Arguments.TryGetValue("item_type", out var type) && type is int itemType ? itemType : 0) == goal.FishType &&
            (step.Arguments.TryGetValue("finish_if_blocked", out var blocked) && Equals(blocked, true)) == goal.EndFishingWhenBlocked &&
            StepText(step.Arguments, "finish_when") == goal.FishingFinishCondition;

        private void ObserveGoalTask(TaskJob job)
        {
            if (job.GoalId == Guid.Empty || !chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) ||
                chat.Goal?.TaskId != job.Id) return;
            var goal = chat.Goal;
            if (job.State == "cancelled")
            {
                if (goal.ReplacingTask == job.Id || goal.AwaitingBody) return;
                goal.Cancelled = true;
                goal.PlanPending = false;
                return;
            }
            if ((job.State == "succeeded" || job.State == "skipped") && goal.AdmittedStages != 0)
            {
                // A skipped conditional operation cannot count as the effect
                // promised by an accepted requirement.
                if (SkippedRequiredStep(job))
                {
                    goal.Progress = "部分必要步骤未执行，目标尚未完成。";
                    goal.AwaitingBody = goal.PlanningPaused = goal.PlanPending = false;
                    return;
                }
                goal.NextStage += goal.AdmittedStages;
                goal.AdmittedStages = 0;
                goal.DiagnosticPlanningCount = 0;
                if (goal.NextStage < goal.Stages.Count) goal.PlanPending = true;
            }
            if (job.State == "succeeded" && !HasFutureStage(goal, job))
                goal.AwaitingBody = goal.PlanningPaused = goal.PlanPending = false;
            if (BlocksGoal(job) && !HasUnsettledResource(job) && !goal.Cancelled)
                goal.PlanPending = true;
        }

        private bool HasLiveGoal(ChatSession chat) => chat.Goal != null && !chat.Goal.Cancelled &&
            taskLedger.TryGetValue(chat.Goal.TaskId, out var job) &&
            (job.Active || BlocksGoal(job) || HasUnsettledResource(job) || chat.Goal.AwaitingBody || HasFutureStage(chat.Goal, job) ||
                actors.TryGetValue(chat.Profile, out var actor) && OwnsContinuousFishing(actor, job.Id));

        private void RetireTaskForBodyChange(Actor actor, string reason)
        {
            bool caughtBeforeRetirement = ConfirmFinishedFishingAtRetirement(actor);
            chats.TryGetValue((actor.Profile.OwnerId, actor.Profile.Id), out var chat);
            var ceaseFire = actor.TaskCeaseFire;
            // The same in-world actor can legally respawn even after all
            // finite steps succeeded. A live cease-fire is still in force.
            var continuingCeaseFire = actor.Body.active && actor.Body.dead && !actor.PermanentDeathPending &&
                ceaseFire != null && (ceaseFire.GoalId == Guid.Empty ||
                    chat?.Goal is ChatGoal issued && issued.Id == ceaseFire.GoalId && !issued.Cancelled) ? ceaseFire : null;
            if (chat != null && HasLiveGoal(chat) &&
                (actor.TaskWork == null || chat.Goal.TaskId == actor.TaskWork.Id))
            {
                var goal = chat.Goal;
                if (!goal.AwaitingBody)
                {
                    goal.AwaitingBody = true;
                    goal.BodyVersion++;
                    goal.PlanPending = true;
                    goal.PlanningPaused |= (actor.TaskWork ?? actor.ContinuousSiteFishing?.Job)?.Paused == true;
                    chat.ControlEpoch++;
                    if (chat.Current != null) StopChat(chat, "队友状态已变化，等待重新核对任务资格。", keepNotice: true);
                }
            }
            // A native grant may complete the last unit after the previous
            // task tick. Death retires body control while retaining that effect.
            if (caughtBeforeRetirement && actor.TaskWork == null)
            {
                actor.TaskCeaseFire = continuingCeaseFire;
                ClearTaskControl(actor);
            }
            else RetireTaskForActor(actor, reason, preserveCompleted: continuingCeaseFire != null, continuingCeaseFire: continuingCeaseFire);
        }

        private bool ResumeBoundFishingGoal(ChatSession chat, ChatGoal goal, TaskJob job, Actor actor, ChatBoundary current)
        {
            if (!goal.AwaitingBody || !goal.PlanPending || chat.Current != null || actor.TaskWork != null ||
                actor.TaskControlId != Guid.Empty || job.State != "cancelled" || job.Steps.Count != 1 || job.Cursor != 0 ||
                job.Iteration != 0 || job.Steps[0].Repeat != 1 || job.Steps[0].Each.Count != 0 || job.Steps[0].Condition != null ||
                job.TravelMethod == CompanionTravelMethod.RequirePylon) return false;
            var caught = job.Receipts.LastOrDefault();
            if (caught == null || caught.Completed == 0 || !IsFishingReceipt(caught, job)) return false;
            var remaining = RemainingGoalPlan(job, goal);
            if (remaining?.Count != 1) return false;
            var args = remaining[0].Arguments;
            if (!args.TryGetValue("quantity", out var amount) || !(amount is int quantity) || quantity <= 0 ||
                StepText(args, "site") != null || StepText(args, "destination") == "site") return false;

            // The original single action and its old anchor already have
            // authority. A legal respawn needs only the remaining catch.
            // A fixed site's old witness or a changed method still needs
            // the ordinary continuation path and fresh observation.
            var continued = SubmitGoalTask(TaskIdentity(current), job.Title, remaining, job.StepAnchors[0], Guid.NewGuid(), goal.Id,
                job.ForbidWormhole, priorStageReceipt: job.PriorStageReceipt, goalStepOffset: job.GoalStepOffset,
                priorGoalReceipts: job.PriorGoalReceipts, chatProcess: job.ChatProcess, chatHistoryEpoch: job.ChatHistoryEpoch,
                requireWorldSpawn: job.RequireWorldSpawn, preferObservedShore: job.PreferObservedShore,
                travelMethod: job.TravelMethod, sourcePylon: job.SourcePylon, destinationPylon: job.DestinationPylon,
                goalOutputMap: job.GoalOutputMap);
            if (continued.TaskId == Guid.Empty) return false;
            CarryGoalFishingProgress(job, continued.TaskId);
            goal.PreviousTasks.Add(job.Id);
            goal.TaskId = continued.TaskId;
            goal.Boundary = current;
            goal.AwaitingBody = goal.PlanPending = false;
            chat.ControlEpoch++;
            return true;
        }

        private bool IsCurrentGoalTask(Guid ownerId, Guid profileId, Guid taskId) =>
            chats.TryGetValue((ownerId, profileId), out var chat) && chat.Goal?.TaskId == taskId && HasLiveGoal(chat);

        private bool PreserveGoalReceipt(TaskJob job) =>
            job.GoalId != Guid.Empty && chats.TryGetValue((job.Identity.OwnerId, job.Identity.ProfileId), out var chat) &&
            chat.Goal?.Id == job.GoalId && (HasLiveGoal(chat) || HasUnsettledResource(job) || chat.Goal.ReplacingTask == job.Id ||
                job.Receipts.Any(row => row.Completed > 0 && IsFishingReceipt(row, job))) &&
            (chat.Goal.TaskId == job.Id || chat.Goal.PreviousTasks.Contains(job.Id));

        private static bool HasFutureStage(ChatGoal goal, TaskJob job) => goal.Stages != null &&
            goal.NextStage < goal.Stages.Count && (job.State == "succeeded" || job.State == "skipped") && !SkippedRequiredStep(job);

        private static bool SkippedRequiredStep(TaskJob job) => job.Receipts.Any(row => row.State == "skipped" &&
            NativeGoalSlot(job, row.StepIndex).HasValue && job.Steps[row.StepIndex].Condition?.Wait != false);

        private CompanionTaskSnapshot CurrentGoalTask(ChatSession chat) => CurrentGoalTask(chat, GetTask(chat.Owner, chat.Profile));

        private CompanionTaskSnapshot CurrentGoalTask(ChatSession chat, CompanionTaskSnapshot latest)
        {
            var goal = chat.Goal;
            if (latest == null || goal == null || latest.TaskId != goal.TaskId) return latest;
            if (goal.Cancelled && latest.State != "cancelled") return WithGoalState("cancelled", "已停止后续步骤。");
            if (goal.PlanningPaused && latest.State != "paused") return WithGoalState("paused", "已暂停后续步骤。");
            if (goal.AwaitingBody) return WithGoalState("waiting", goal.PlanningConnectionProblem ?? "等待队友恢复活动并重新核对剩余任务。");
            if (goal.PlanningConnectionProblem != null)
            {
                string state = taskLedger.TryGetValue(goal.TaskId, out var job) && HasFutureStage(goal, job) ? "blocked" : latest.State;
                return WithGoalState(state, latest.Detail + " " + goal.PlanningConnectionProblem);
            }
            if (goal.PlanningProblem != null)
            {
                // A later planner problem adds context to the original body
                // receipt. An actual failure or partial result remains visible.
                string state = latest.State == "failed" || latest.State == "partial" ? latest.State : "blocked";
                return WithGoalState(state, latest.Detail + " " + goal.PlanningProblem);
            }
            if (latest.State == "succeeded" && actors.TryGetValue(chat.Profile, out var actor) &&
                OwnsContinuousFishing(actor, latest.TaskId))
            {
                var activity = actor.Fishing;
                // Keep the real wet-cast receipt when presenting the ongoing
                // lease. Later pauses use the current native activity status.
                return activity?.CastConfirmed == true && !activity.Defending && activity.GearNotice == 0 && !activity.AwaitingTile.HasValue
                    ? WithGoalState("running", latest.Detail)
                    : WithGoalState("waiting", ContinuousFishingStatus(actor) ?? "队友正在核对当前钓位。");
            }
            if (goal.Stages == null) return latest;
            if (goal.NextStage >= goal.Stages.Count || latest.State != "succeeded" && latest.State != "skipped") return latest;
            return WithGoalState("blocked", goal.AdmittedStages != 0 ? "部分必要步骤未执行，目标尚未完成。" :
                (goal.HistoryTextRetired ? "当前阶段已完成，等待下一阶段。" :
                    "当前阶段已完成，等待下一阶段：" + goal.Stages[goal.NextStage].Id + "。"));

            CompanionTaskSnapshot WithGoalState(string state, string detail) => new CompanionTaskSnapshot(latest.TaskId, state,
                latest.Title, goal.Stages == null ? latest.StepIndex : goal.NextStage, goal.Stages?.Count ?? latest.StepCount,
                detail, latest.Attempts, latest.Revision, goal.Id);
        }

        // A blocked local route is still owned by the native navigator.
        // Only a settled failure can hand control back to the goal planner.
        private static bool BlocksGoal(TaskJob job) => job.State == "failed" || job.State == "partial" ||
            job.State == "skipped" && SkippedRequiredStep(job);

        private static string GoalEvent(ChatGoal goal, TaskJob job, long revision)
        {
            var receipt = job.Receipts.LastOrDefault();
            // Exclude prose, coordinates, protocol IDs and timestamps. A new
            // world-material revision can supply evidence after a stable failure.
            return goal.Version + ":" + goal.NextStage + ":" + job.Cursor + ":" + (receipt?.Operation ?? "") + ":" + job.State + ":" +
                (receipt?.Reason ?? "") + ":" + (receipt?.Completed ?? 0) + ":" + revision;
        }

        private void PumpGoalPlans()
        {
            foreach (var chat in chats.Values)
            {
                var goal = chat.Goal;
                if (goal == null || goal.Cancelled || goal.PlanningPaused || chat.Planner != null || chat.Clearing != null ||
                    chat.Loading != null || !taskLedger.TryGetValue(goal.TaskId, out var job)) continue;
                if (chatRuns.Count >= 8 && !goal.AwaitingBody) continue;
                bool advance = HasFutureStage(goal, job);
                bool diagnostic = !advance && !goal.AwaitingBody;
                if (HasUnsettledResource(job)) continue;
                var profile = ChatProfile(chat.Owner, chat.Profile);
                if (profile == null || profile.DataEpoch != goal.Boundary.DataEpoch || session != goal.Boundary.WorldSession ||
                    !TryFishingActor(chat.Owner, chat.Profile, out var actor) ||
                    !goal.AwaitingBody && actor.Generation != job.Identity.Activation) continue;
                if (goal.AwaitingBody && goal.PlanPending)
                {
                    // Local recovery keeps the earlier goal's wire identity;
                    // its native authority survives a change of model settings.
                    var current = ChatBoundaryOf(profile, goal.Boundary.Connection, ChatPresenceOf(profile, out _), canAct: true);
                    if (ResumeBoundFishingGoal(chat, goal, job, actor, current) ||
                        ResumeBoundExtractionGoal(chat, goal, job, actor, current))
                    {
                        goal.PlanningConnectionProblem = null;
                        continue;
                    }
                }
                string methodEvent = LiveGoalMethodEvent(actor, job, goal);
                if (diagnostic && ((!BlocksGoal(job) && methodEvent == null) ||
                    goal.DiagnosticPlanningCount >= 4 && goal.RetryPlanningEvent == null)) continue;
                if (chatRuns.Count >= 8) continue;
                if (ChatConnections.TryResolve(chat.Owner, chat.Profile, out var connection, out var problem))
                {
                    if (connection.WireIdentity != goal.Boundary.Connection)
                        problem = "模型连接已变化，原委托等待下一步。";
                    else if (!CompanionChat.CanStartAutomatically(connection))
                        problem = "当前模型方案需手动发起请求，原委托等待下一步。";
                    else problem = CompanionChat.GameToolsUnavailable(connection);
                }
                if (!String.IsNullOrEmpty(problem))
                {
                    if (goal.PlanningConnectionProblem != problem)
                    {
                        goal.PlanningConnectionProblem = problem;
                        PublishGoalChatState(chat, goal, CurrentGoalTask(chat, job.View));
                    }
                    continue;
                }
                goal.PlanningConnectionProblem = null;
                bool resourcesImproved = GoalResourcesImproved(goal, job, actor);
                var blocker = job.Receipts.LastOrDefault()?.Reason;
                if (diagnostic && (blocker == "fishing_bait" || blocker == "fishing_gear") && !resourcesImproved)
                {
                    // Alternative water cannot replenish equipment or bait.
                    // Keep the original reason until a real supply changes.
                    goal.PlanPending = false;
                    continue;
                }
                long evidence = GoalWorldRevision(goal, job, actor);
                if (resourcesImproved) evidence++;
                if (!goal.PlanPending && evidence == goal.WorldRevision && methodEvent == null) continue;
                string eventKey = (goal.AwaitingBody ? "body:" + goal.BodyVersion + ":" : "") +
                    (methodEvent == null ? GoalEvent(goal, job, evidence) :
                        goal.Version + ":" + goal.NextStage + ":" + job.Cursor + ":" + methodEvent + ":" + evidence);
                bool retry = goal.RetryPlanningEvent == eventKey;
                if (retry && unchecked((int)(Main.GameUpdateCount - goal.RetryPlanningAt)) < 0) continue;
                goal.PlanPending = false;
                goal.WorldRevision = evidence;
                if (!retry && !goal.PlanningEvents.Add(eventKey)) continue;
                goal.RetryPlanningEvent = null;
                goal.PlanningProblem = null;
                if (diagnostic && !retry) goal.DiagnosticPlanningCount++;
                StartGoalPlan(chat, goal, job, connection, eventKey, retry, diagnostic && !retry, methodEvent);
            }
        }

        private static string LiveGoalMethodEvent(Actor actor, TaskJob job, ChatGoal goal)
        {
            var travel = actor.TaskTravel;
            if (actor.TaskWork != job || travel == null || travel.Arrived || travel.Temporary || job.Paused) return null;
            var navigator = actor.Behavior.Navigator;
            var route = navigator.ReadTaskProgress(travel.Feet);
            int candidates = navigator.PylonCandidates;
            bool newPylon = candidates > goal.PylonCandidateCount && !navigator.PylonConfirmed;
            goal.PylonCandidateCount = candidates;
            // The graph has actually consulted its eligible routes for this
            // contact. Sampling, local planning and terrain waits stay local.
            if (route.QueryStatus == NavigationQueryStatus.NoRouteInKnownGraph && route.Waiting == CompanionNavigationWait.None &&
                route.Scope == CompanionNavigationFailureScope.Route)
                return "route_exhausted:" + travel.Feet.ToTileCoordinates() + ":pylon_options:" + candidates;
            return newPylon && route.Scope == CompanionNavigationFailureScope.Route ? "new_pylon_options:" + candidates : null;
        }

        private long GoalWorldRevision(ChatGoal goal, TaskJob job, Actor actor)
        {
            var memory = SharedWorldMemory;
            if (memory == null || job.Cursor >= job.Steps.Count)
                return goal.WorldRevision;
            bool dependencyChanged = false;
            if (job.SiteReadEvidence?.Length > 0 && job.SiteEvidenceRevision != memory.SiteTerrainStamp)
            {
                dependencyChanged = job.SiteReadEvidence.Any(read => memory.SiteTerrainChanged(read.Bounds,
                    Math.Max(read.Revision, job.SiteEvidenceRevision)));
                job.SiteEvidenceRevision = memory.SiteTerrainStamp;
            }
            if (goal.SiteCursor == memory.SitePageVersion)
                return dependencyChanged ? goal.WorldRevision + 1 : goal.WorldRevision;
            var next = job.Steps[job.Cursor];
            // A fish_at job can retain casting terrain without using the
            // published site catalogue. Do not consume its sole terrain wakeup.
            if (next.Operation != "investigate_site")
                return dependencyChanged ? goal.WorldRevision + 1 : goal.WorldRevision;
            var args = next.Arguments;
            if (!TrySiteSpec(actor, job.StepAnchors[job.Cursor], StepText(args, "biome"), StepText(args, "liquid"),
                StepText(args, "purpose"), StepText(args, "relative_to"), StepText(args, "reference"),
                args.TryGetValue("radius", out var r) && r is int radius ? radius : 0, out var spec,
                args.TryGetValue("ore_type", out var o) && o is int ore ? ore : -1))
                return dependencyChanged ? goal.WorldRevision + 1 : goal.WorldRevision;
            bool siteIndexChanged = memory.ReadRelevantSiteEvidence(ref goal.SiteCursor, spec.Center, spec.Radius, spec.Liquid, spec.Ore);
            return dependencyChanged || siteIndexChanged
                ? goal.WorldRevision + 1 : goal.WorldRevision;
        }

        private bool GoalResourcesImproved(ChatGoal goal, TaskJob job, Actor actor)
        {
            if (job.Cursor >= job.Steps.Count || unchecked((int)(Main.GameUpdateCount - goal.NextResourceEvidenceCheck)) < 0)
                return false;
            var next = job.Steps[job.Cursor];
            bool fishing = next.Operation == "fish_at" || next.Operation == "investigate_site" && StepText(next.Arguments, "finish") == "fish";
            // Only failed or blocked goals sample the next native operation's
            // prerequisites. Do not run recipe or equipment probes in ordinary
            // task ticks, and do not wake on unrelated inventory changes.
            goal.NextResourceEvidenceCheck = Main.GameUpdateCount + (next.Operation == "craft_item" ? 300u : 120u);
            int current;
            if (fishing)
            {
                FishingNativeBait(actor.Body, out int bait, out _);
                current = (TryFishingRod(actor, NormalizeSiteLiquid(StepText(next.Arguments, "liquid")), out _) ? 1 : 0) |
                    (bait > 0 ? 2 : 0);
            }
            else if (next.Operation == "craft_item")
            {
                var available = TryGetTaskObservation(job.Identity, "craft_availability", next.Arguments, job.StepAnchors[job.Cursor]);
                current = available.State == "succeeded" && available.Value != null ? available.Completed : 0;
            }
            else if (next.Operation == "transfer_item" && next.Arguments.TryGetValue("item_type", out var item) && item is int type)
            {
                var source = StepText(next.Arguments, "source");
                int keep = next.Arguments.TryGetValue("keep_amount", out var reserve) && reserve is int retained ? retained : 0;
                current = !String.IsNullOrEmpty(source) && TryTaskResourceEnd(actor, source, out var endpoint, out _,
                    observation: true, requireReach: false) ? Math.Max(0, CountResourceEndpoint(actor, endpoint, type) - keep) : 0;
            }
            else if (job.CopperNeeded is long price)
                current = CompanionNurseWallet.TryBalance(actor.Body, out var balance) && balance >= price ? 1 : 0;
            else return false;
            int previous = goal.ResourceEvidenceTask == job.Id && goal.ResourceEvidenceStep == job.Cursor ? goal.ResourceEvidence : -1;
            goal.ResourceEvidenceTask = job.Id;
            goal.ResourceEvidenceStep = job.Cursor;
            goal.ResourceEvidence = current;
            return previous >= 0 && (fishing ? (current & ~previous) != 0 : current > previous);
        }

        private void StartGoalPlan(ChatSession chat, ChatGoal goal, TaskJob job, LlmConnectionSnapshot connection, string eventKey,
            bool retry, bool reservedDiagnostic, string methodEvent)
        {
            var profile = ChatProfile(chat.Owner, chat.Profile);
            var boundary = ChatBoundaryOf(profile, connection, ChatPresenceOf(profile, out _));
            string facts = GoalFacts(goal, CurrentGoalTask(chat, job.View)) +
                "\n已受理阶段的剩余步骤：" + (DescribeGoalPlan(goal, RemainingGoalPlan(job, goal)) ?? "现有回执不足以安全重试。");
            string plannerEvent = "本机事件：根据上面的原生回执评估如何继续当前目标。" +
                (methodEvent != null ? "当前接驳已穷尽已知路线，可核实能改变选择的交通办法。" : "");
            var tools = goal.Action == null ? PlanContinuationTools : SiteContinuationTools;
            string instructions = "你是 Terraria 队友。此请求由游戏执行回执触发，权限来自同一目标的玩家委托。" +
                "使用 find_game 查看实际现场、装备和可用方法。observe_travel 查询当前交通和晶塔，revise_goal_travel 更新同一目标的交通。" +
                "提交保持原地点、范围、收尾和剩余效果的计划。" +
                (goal.Action == null ? "用 start_local_task 的 steps 提交剩余步骤。" : "用 start_local_task 的 steps 提交剩余步骤，或用空参数和可选 site 换同条件的现场候选。") +
                "已核实完成的效果不重做。没有合法方案时说明具体缺项。\n" + facts;
            var wire = new List<LlmMessage> { LlmMessage.User(plannerEvent) };
            var run = new ChatRun
            {
                Conversation = chat, Boundary = boundary, Connection = connection, HistoryEpoch = chat.HistoryEpoch,
                UsageEpoch = chat.UsageEpoch, Anchor = goal.Anchor, Authority = goal.Permission ?? new ChatAuthority(""), ToolsEnabled = true,
                ResumeGoal = goal, ResumeTask = job.Id, ResumeVersion = goal.Version, StartingControlEpoch = chat.ControlEpoch,
                ResumeLeg = CurrentGoalLeg(job), ResumeStage = goal.NextStage,
                ResumeUnsettled = HasUnsettledResource(job), ResumeReceipts = job.View.Attempts,
                PlanningEventKey = eventKey, RetriedPlan = retry, ReservedDiagnosticPlan = reservedDiagnostic,
                Wire = wire, Stop = CancellationTokenSource.CreateLinkedTokenSource(chatLifetime.Token)
            };
            chat.Planner = run;
            chatRuns.Add(run);
            var token = run.Stop.Token;
            // The shared network lease spans a provider exchange only. A
            // background write deferred for a new player may not occupy the
            // very network capacity that player's turn needs to release it.
            run.Task = Task.Run(() =>
                    CompanionChat.RunAsync(chatTransport, connection, instructions, wire, tools,
                        (call, ct) => QueueChatTool(run, call, ct), null, token, originalText: plannerEvent,
                        trustedRuntimeEvent: true,
                        network: chatNetwork,
                        providerBudgetSeconds: connection.RunTimeoutSeconds,
                        sendAdmission: start => StartChatSend(run, start),
                        recoverActionFormat: () => Volatile.Read(ref run.AcceptedEffect) == 0,
                        processId: run.ProcessId, hostAdmitted: () => Volatile.Read(ref run.AcceptedEffect) != 0,
                        progress: update => Volatile.Write(ref run.Progress, update),
                        usage: sample =>
                        {
                            Interlocked.Increment(ref run.NetworkExchanges);
                            run.Exchanges.Enqueue(sample);
                        }), token);
        }

        private bool GoalPlanCurrent(ChatRun run)
        {
            var chat = run.Conversation;
            var goal = run.ResumeGoal;
            return chat.Goal == goal && !goal.Cancelled && !goal.PlanningPaused &&
                goal.TaskId == run.ResumeTask && goal.Version == run.ResumeVersion &&
                chat.ControlEpoch == run.StartingControlEpoch && goal.NextStage == run.ResumeStage &&
                taskLedger.TryGetValue(run.ResumeTask, out var job) && run.ResumeLeg.Equals(CurrentGoalLeg(job)) &&
                HasUnsettledResource(job) == run.ResumeUnsettled &&
                (ReferenceEquals(run.ResumeReceipts, job.View.Attempts) ||
                    EffectReceiptFacts(run.ResumeReceipts).SequenceEqual(EffectReceiptFacts(job.View.Attempts)));
        }

        private static IEnumerable<(Guid Attempt, string State, int Amount, string Value)> EffectReceiptFacts(
            IReadOnlyList<CompanionTaskAttempt> attempts) =>
            attempts.Where(row => row.Issued || row.Completed > 0 || row.Value != null)
                .Select(row => (row.AttemptId, row.State, row.Completed, row.Value));

        private void FinishGoalPlan(ChatRun run)
        {
            run.Conversation.Planner = null;
            if (run.Task.IsFaulted) _ = run.Task.Exception;
            if (!GoalPlanCurrent(run) || run.SubmittedPlans.Count != 0) return;
            if (run.SendConnectionChanged && !run.SendStarted) RestoreUnsentGoalEvent(run);
            else ScheduleGoalRetry(run);
        }

        private void StopGoalPlan(ChatSession chat, bool retry, bool connectionChanged = false)
        {
            var run = chat.Planner;
            if (run == null) return;
            RetireChatSend(run);
            chat.Planner = null;
            if (retry && run.SubmittedPlans.Count == 0 && chat.Goal == run.ResumeGoal &&
                chat.Goal.Version == run.ResumeVersion && chat.Goal.TaskId == run.ResumeTask)
            {
                if ((connectionChanged || run.SendConnectionChanged) && !run.SendStarted) RestoreUnsentGoalEvent(run);
                else ScheduleGoalRetry(run);
            }
            _ = Task.Run(() => { try { run.Stop.Cancel(); } catch (ObjectDisposedException) { } });
        }

        private static void RestoreUnsentGoalEvent(ChatRun run)
        {
            var goal = run.ResumeGoal;
            // A connection change may win after scheduling but before the
            // final transport start. Return only that unsent reservation.
            goal.PlanPending = true;
            if (run.RetriedPlan) goal.RetryPlanningEvent = run.PlanningEventKey;
            else goal.PlanningEvents.Remove(run.PlanningEventKey);
            if (run.ReservedDiagnosticPlan) goal.DiagnosticPlanningCount--;
        }

        private void ScheduleGoalRetry(ChatRun run)
        {
            var goal = run.ResumeGoal;
            // Retry only a failure before any billed exchange. Once sent,
            // the same stage needs fresh evidence or an explicit resume.
            if (!run.RetriedPlan && !run.SendStarted && Volatile.Read(ref run.NetworkExchanges) == 0 && run.Task.IsCompleted)
            {
                goal.PlanPending = true;
                goal.RetryPlanningEvent = run.PlanningEventKey;
                goal.RetryPlanningAt = Main.GameUpdateCount + 300;
                return;
            }
            string reason = run.ActionRejection ?? (run.Task.Status == TaskStatus.RanToCompletion ?
                run.Task.GetAwaiter().GetResult().LocalNotice : null);
            if (reason == null && run.Task.IsFaulted && run.Task.Exception?.GetBaseException() is LlmException failure)
                reason = failure.Message;
            goal.PlanningProblem = "暂时无法确定下一步。" + (reason ?? "新情况出现时会重新核对，也可以暂停后继续。");
            PublishGoalChatState(run.Conversation, goal, CurrentGoalTask(run.Conversation));
        }

        private static IReadOnlyList<CompanionTaskStep> RemainingGoalPlan(TaskJob job, ChatGoal goal)
        {
            var result = job.Steps.Skip(job.Cursor).ToArray();
            if (result.Length == 0) return result;
            var first = result[0];
            var current = job.Receipts.LastOrDefault(row => row.StepIndex == job.Cursor && row.Iteration == job.Iteration);
            // A missing native confirmation is neither spendable output nor
            // a license to repeat the same irreversible attempt.
            if (current?.Issued == true && current.State == "unconfirmed") return null;
            int complete = Math.Max(0, (current?.Completed ?? 0) - CarriedFishingCount(job, job.Cursor, job.Iteration));
            long copper = current?.CopperSpent ?? 0;
            int remainingRepeats = first.Each.Count == 0 ? first.Repeat - job.Iteration : 1;
            var bindings = first.Each.Skip(job.Iteration).ToArray();
            if (complete <= 0 && copper == 0)
            {
                if (job.Iteration != 0)
                    result[0] = new CompanionTaskStep(first.Operation, first.Arguments, remainingRepeats, first.Condition, bindings);
                return result;
            }

            // Native receipts settle each iteration separately. A partial
            // iteration keeps just its outstanding effect alongside the
            // untouched iterations. Splitting cannot renumber receipt inputs.
            var scopedArgs = bindings.Length == 0 ? first.Arguments : MergeTaskArguments(first.Arguments, bindings[0]);
            var args = scopedArgs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            if (copper > 0)
            {
                if (!args.TryGetValue("budget_copper", out var ceiling) || !(ceiling is int budget) || copper >= budget)
                    return null;
                args["budget_copper"] = budget - (int)copper;
            }
            if (complete > 0)
            {
                var quantityField = first.Operation == "reforge_item" ? "attempts" : args.ContainsKey("amount") ? "amount" : "quantity";
                if (!args.TryGetValue(quantityField, out var raw) || !(raw is int requested) || complete >= requested)
                    return null;
                args[quantityField] = requested - complete;
            }
            result[0] = new CompanionTaskStep(first.Operation, args, condition: first.Condition);
            if (remainingRepeats == 1 && bindings.Length <= 1) return result;
            if (job.Steps.Any(UsesStepReference) ||
                goal.Stages?.Skip(goal.NextStage).SelectMany(stage => stage.Options).SelectMany(plan => plan).Any(UsesStepReference) == true)
                return null;
            var untouched = new CompanionTaskStep(first.Operation, first.Arguments,
                bindings.Length == 0 ? remainingRepeats - 1 : 1, first.Condition, bindings.Skip(1).ToArray());
            return result.Take(1).Concat(new[] { untouched }).Concat(result.Skip(1)).ToArray();
        }

        private static string DescribeRemainingPlan(IReadOnlyList<CompanionTaskStep> steps) => steps == null ? null : String.Join(" → ",
            steps.Select(step => step.Operation + "(" + String.Join(", ", step.Arguments.Select(pair => pair.Key + "=" + pair.Value)) + ")"));

        // A cleared goal keeps its permissions and plan in the game. Only
        // registered operations and typed selectors cross into a fresh turn.
        private string DescribeGoalPlan(ChatGoal goal, IReadOnlyList<CompanionTaskStep> steps)
        {
            if (!goal.HistoryTextRetired || steps == null) return DescribeRemainingPlan(steps);
            return String.Join(" → ", steps.Select(step =>
            {
                var operation = taskOperations[step.Operation];
                var fields = operation.Fields.Where(field => step.Arguments.TryGetValue(field.Name, out var value) &&
                    (IsStepReference(value as string) || field.Accepts(value) && (field.Kind != "string" || field.Options.Length != 0)));
                return operation.Tool.Name + "(" + String.Join(", ", fields.Select(field => field.Name + "=" + step.Arguments[field.Name])) + ")";
            }));
        }

        private string GoalFacts(ChatGoal goal, CompanionTaskSnapshot task)
        {
            if (goal == null || task == null) return "";
            return "已登记目标 " + goal.Id.ToString("N") + " / " + goal.Version +
                (goal.HistoryTextRetired ? "。" : "，来自玩家消息 " + goal.MessageId.ToString("N") + "。原始委托资料：" + goal.RawEvidence) +
                "\n当前交通：" + goal.TravelMethod +
                (goal.ForbidWormhole ? "\n权限限制：禁止虫洞。" : "") +
                (goal.HistoryTextRetired || goal.PlanOrigins.Count == 0 ? "" : "\n最近一次后续要求修改：" + goal.PlanOrigins.Last().Text) +
                (goal.Action == null ? "" : "\n执行目标：" + goal.Action + (goal.HistoryTextRetired ? "" : " " + goal.Subject) + "，群系 " + (goal.Biome ?? "不限") +
                    "，液体 " + (goal.Liquid ?? "不限") + "，参照 " + (goal.RelativeTo ?? "未指定") +
                    (goal.Radius == 0 ? "" : "，限 " + goal.Radius + " 格") +
                    (goal.Quantity == 0 ? "" : "，初始渔获数量 " + goal.Quantity) +
                    (goal.Finish == null ? "" : "，收尾 " + goal.Finish)) +
                (goal.Stages == null ? "" : "\n尚待完成的要求：" + String.Join("\n", goal.Stages.Skip(goal.NextStage)
                    .Select((stage, index) => (goal.HistoryTextRetired ? "阶段 " + (goal.NextStage + index + 1) : stage.Id) + "：" +
                        String.Join(" 或 ", stage.Options.Select(option => DescribeGoalPlan(goal, option)))))) +
                (goal.HistoryTextRetired ? "" : String.Concat(goal.PreviousTasks.Skip(Math.Max(0, goal.PreviousTasks.Count - 3))
                    .Where(id => taskLedger.ContainsKey(id)).Select(id => "\n已核旧阶段：" + FormatTask(taskLedger[id].View)))) +
                "\n当前任务事实：" + (goal.HistoryTextRetired ? FormatRetainedTaskStatus(task) : FormatTask(task));
        }

        private void SubmitReplannedGoal(ChatCommand command, CompanionTaskIdentity identity, IReadOnlyList<CompanionTaskStep> steps)
        {
            var run = command.Run;
            var chat = run.Conversation;
            var goal = run.ResumeGoal;
            if (chat.Goal != goal || goal.Cancelled || goal.PlanningPaused || goal.Version != run.ResumeVersion || run.StartingControlEpoch != chat.ControlEpoch ||
                goal.TaskId != run.ResumeTask || !taskLedger.TryGetValue(run.ResumeTask, out var job) ||
                (!BlocksGoal(job) && !HasFutureStage(goal, job) && !goal.AwaitingBody) || HasUnsettledResource(job))
            { RejectChatTool(command, "当前目标、控制资格或原生回执已变化。"); return; }

            var remaining = RemainingGoalPlan(job, goal);
            if (remaining == null)
            { RejectChatTool(command, "当前回执不足以安全重试，已确认的效果仍保留。"); return; }
            var anchor = goal.Anchor;
            var fishingCheck = new ChatAuthority.Cost();
            if (!AuthorizeFishingPlan(run, steps, anchor, fishingCheck))
            { RejectChatTool(command, fishingCheck.Denial, code: "site_constraint"); return; }
            ChatAuthority.Cost cost = null;
            var previousCost = goal.CurrentCost;
            bool releasedCost = false;
            int admitted = goal.AdmittedStages;
            bool advance = HasFutureStage(goal, job) || goal.AwaitingBody && goal.Stages != null && remaining.Count == 0;
            int completedPrefix = job.Cursor;
            IReadOnlyList<int?> outputSlots = null;
            PlayerEffect[][] accounting = null;
            bool reselectedSite = !advance && PreservesRemainingSite(run, goal, remaining, steps);
            if (advance)
            {
                admitted = MatchGoalStages(goal, steps, out outputSlots);
                accounting = ProjectPlanAccounting(goal, outputSlots);
                if (admitted == 0 || !AuthorizeChatPlan(run, steps, out cost, out anchor, declared: true, staged: true,
                    accounting: accounting))
                { RejectChatTool(command, cost?.Denial ?? "后续计划须满足尚未完成的阶段要求和原许可。"); return; }
            }
            else if (!reselectedSite && (remaining.Count == 0 || !PreservesStageRequirements(remaining, steps, goal)))
            {
                bool switchBeforeEffects = !job.Receipts.Any(row => row.Issued || row.Completed > 0 && HasStageEffect(job, goal, row.StepIndex));
                bool alternateRegisteredStage = switchBeforeEffects && goal.Stages != null &&
                    MatchGoalStages(goal, steps, out outputSlots) == admitted && admitted != 0;
                bool alternateSite = switchBeforeEffects && goal.Action != null && AllowedSitePlan(run, goal, steps, localSkill: false);
                if (!alternateRegisteredStage && !alternateSite)
                { RejectChatTool(command, "后续计划须保留未完成的对象、数量和顺序。当前剩余：" + DescribeGoalPlan(goal, remaining)); return; }
                completedPrefix = 0;
                if (alternateRegisteredStage)
                {
                    accounting = ProjectPlanAccounting(goal, outputSlots);
                    if (previousCost != null) { goal.Permission.Release(previousCost); releasedCost = true; }
                    if (!AuthorizeChatPlan(run, steps, out cost, out anchor, declared: true, staged: true,
                        accounting: accounting))
                    {
                        if (releasedCost) goal.Permission.Commit(previousCost);
                        RejectChatTool(command, cost.Denial ?? ChatAuthority.Denied);
                        return;
                    }
                }
            }
            else if (!reselectedSite && goal.Permission != null && !SameNativeAttempt(remaining, steps))
            {
                // Equivalent effects can still select a new physical input.
                // Recheck method authority while retaining any stock or
                // budget already committed to a partially completed stage.
                if (previousCost != null) { goal.Permission.Release(previousCost); releasedCost = true; }
                bool hasEffects = job.Receipts.Any(row => row.Issued || row.Completed > 0 && HasStageEffect(job, goal, row.StepIndex));
                if (job.GoalOutputMap != null)
                    outputSlots = MapRemainingGoalOutputs(goal, job, remaining, steps);
                accounting = ProjectRemainderAccounting(goal, job, steps, outputSlots);
                bool allowed = (job.GoalOutputMap == null || outputSlots != null) &&
                    AuthorizeChatPlan(run, steps, out cost, out anchor, declared: true, staged: true,
                        remainingEffect: hasEffects, accounting: accounting);
                if (allowed && hasEffects)
                {
                    // The new plan may use only the original payment accounts.
                    // Their already settled copper stays on the commission.
                    allowed = cost.Payments.Values.All(payment => previousCost?.Payments.Values.Contains(payment) == true) &&
                        cost.Items.All(item => previousCost != null && previousCost.Items.TryGetValue(item.Key, out long held) && held >= item.Value);
                    if (allowed)
                    {
                        if (releasedCost) goal.Permission.Commit(previousCost);
                        releasedCost = false;
                        cost = null;
                    }
                }
                if (!allowed)
                {
                    if (releasedCost) goal.Permission.Commit(previousCost);
                    RejectChatTool(command, cost?.Denial ?? "替代方法超出仍有效的许可。");
                    return;
                }
            }
            if (goal.ForbidWormhole && steps.Any(WormholeStep))
            {
                if (releasedCost) goal.Permission.Commit(previousCost);
                RejectChatTool(command, "当前委托禁止使用虫洞药水。");
                return;
            }
            int offset = job.GoalStepOffset + completedPrefix;
            var priorReceipts = GoalOutputSlots(job, completedPrefix);
            var priorAdjacent = PreviousGoalReceipt(job, completedPrefix);
            if (job.GoalOutputMap != null && outputSlots == null)
            {
                outputSlots = MapRemainingGoalOutputs(goal, job, remaining, steps);
                if (outputSlots == null)
                {
                    if (releasedCost) goal.Permission.Commit(previousCost);
                    RejectChatTool(command, "后续效果仍依赖原版回执。请保留实际输出，辅助查询可独立调整。");
                    return;
                }
            }
            if (!ReferencesEarlierGoalSteps(steps, offset, outputSlots, priorReceipts, UsableGoalOutput(priorAdjacent)))
            {
                if (releasedCost) goal.Permission.Commit(previousCost);
                RejectChatTool(command, "步骤只能引用同一目标中位于它之前的实际回执。");
                return;
            }
            var fixedSites = FixedGoalSiteReferences(goal, steps);
            if (fixedSites != null && (!actors.TryGetValue(run.Boundary.Profile, out var siteActor) ||
                fixedSites.Any(site => !HasCurrentFixedSite(siteActor, site))))
            {
                if (releasedCost) goal.Permission.Commit(previousCost);
                RejectChatTool(command, "已指定的现场已变化或无法核实，请重新核实原地点。", code: "site_witness");
                return;
            }
            Guid previous = goal.TaskId;
            // The old job may be blocked but still own the body. Detach it
            // from this goal before SubmitTask retires its native controls.
            goal.ReplacingTask = previous;
            CompanionTaskSnapshot result;
            try
            {
                result = SubmitGoalTask(identity, goal.HistoryTextRetired ? "原委托续办" : job.Title, steps, anchor, Guid.NewGuid(), goal.Id,
                    goal.ForbidWormhole, job.Cursor == 0 ? job.ExactFirstItem : null,
                    priorAdjacent, offset, priorReceipts,
                    run.ProcessId, run.HistoryEpoch, job.RequireWorldSpawn, job.PreferObservedShore,
                    goal.TravelMethod, goal.SourcePylon, goal.DestinationPylon, outputSlots);
            }
            finally { goal.ReplacingTask = Guid.Empty; }
            goal.TaskId = result.TaskId != Guid.Empty ? result.TaskId : previous;
            if (result.TaskId != Guid.Empty)
            {
                taskLedger[result.TaskId].FixedSiteReferences = fixedSites;
                taskLedger[result.TaskId].AccountingEffects = NativeAccountingOrdinals(goal,
                    accounting ?? ProjectRemainderAccounting(goal, job, steps, outputSlots));
                if (!advance) CarryGoalFishingProgress(job, result.TaskId);
                if (cost != null) goal.Permission.Commit(cost);
                goal.AwaitingBody = false;
                goal.Boundary = run.Boundary;
                if (cost != null || advance) goal.CurrentCost = cost;
                goal.AdmittedStages = admitted;
                goal.PreviousTasks.Add(previous);
                if (job.Identity.Activation == identity.Activation && job.TravelMethod == goal.TravelMethod &&
                    job.SourcePylon == goal.SourcePylon && job.DestinationPylon == goal.DestinationPylon &&
                    actors.TryGetValue(run.Boundary.Profile, out var continuingBody))
                    continuingBody.Behavior.Navigator.CarryPylonReceipt(previous, result.TaskId);
                run.SubmittedPlans.Add(PlanFingerprint(steps), result.TaskId);
                MarkChatEffectAccepted(run);
            }
            else if (releasedCost) goal.Permission.Commit(previousCost);
            if (goal.HistoryTextRetired)
                CompleteChatTaskQuery(command, result, error: result.TaskId == Guid.Empty, show: false);
            else
                CompleteChatQuery(command, FormatTask(result), FormatTaskPublic(result), error: result.TaskId == Guid.Empty, show: false,
                    privateFact: FormatTask(result));
        }

        private static PlayerEffect[][] ProjectRemainderAccounting(ChatGoal goal, TaskJob job,
            IReadOnlyList<CompanionTaskStep> steps, IReadOnlyList<int?> slots)
        {
            if (slots == null || job.AccountingEffects == null) return ProjectPlanAccounting(goal, slots);
            var accounts = new Dictionary<int, Queue<int?>>();
            for (int index = job.Cursor; index < job.Steps.Count; index++)
            {
                int? slot = NativeGoalSlot(job, index);
                var bound = job.AccountingEffects[index];
                if (!slot.HasValue || bound == null) continue;
                if (!accounts.TryGetValue(slot.Value, out var queue))
                    accounts.Add(slot.Value, queue = new Queue<int?>());
                // A repeat shares one effect; Each owns one per original
                // binding. Keep the native suffix, even through repeated
                // replacement or a partial Each split across two job rows.
                int start = index == job.Cursor ? job.Iteration : 0;
                if (job.Steps[index].Each.Count == 0)
                {
                    for (int iteration = start; iteration < job.Steps[index].Repeat; iteration++) queue.Enqueue(bound[0]);
                }
                else foreach (var effect in bound.Skip(start)) queue.Enqueue(effect);
            }
            var result = new PlayerEffect[steps.Count][];
            for (int index = 0; index < steps.Count; index++)
            {
                int? slot = slots[index];
                if (!slot.HasValue || !accounts.TryGetValue(slot.Value, out var queue) || queue.Count == 0) continue;
                int iterations = steps[index].Each.Count == 0 ? steps[index].Repeat : steps[index].Each.Count;
                if (queue.Count < iterations) continue;
                var group = new PlayerEffect[Math.Max(1, steps[index].Each.Count)];
                for (int iteration = 0; iteration < iterations; iteration++)
                {
                    int? effect = queue.Dequeue();
                    if (iteration < group.Length && effect.HasValue) group[iteration] = goal.PlayerPermission.Effects[effect.Value];
                }
                result[index] = group;
            }
            return result;
        }

        private static Dictionary<int, CompanionTaskAttempt> GoalOutputSlots(TaskJob job, int completedPrefix)
        {
            var priorReceipts = job.PriorGoalReceipts?.ToDictionary(pair => pair.Key, pair => pair.Value) ??
                new Dictionary<int, CompanionTaskAttempt>();
            foreach (var rows in job.Receipts.Where(row => row.StepIndex < completedPrefix && NativeGoalSlot(job, row.StepIndex).HasValue)
                .GroupBy(row => NativeGoalSlot(job, row.StepIndex).Value))
                priorReceipts[rows.Key] = rows.Last();
            return priorReceipts;
        }

        private IReadOnlyList<int?> MapRemainingGoalOutputs(ChatGoal goal, TaskJob job,
            IReadOnlyList<CompanionTaskStep> remaining, IReadOnlyList<CompanionTaskStep> proposed)
        {
            if (job.GoalOutputMap == null) return null;
            var slots = new int?[proposed.Count];
            int remainingCount = job.Steps.Count - job.Cursor;
            // A split partially completed repeat keeps both execution rows
            // attached to the original declared output.
            int split = remaining.Count - remainingCount;
            int? Slot(int index) => NativeGoalSlot(job, job.Cursor + Math.Max(0, index - split));
            return split >= 0 && TryProjectOutputs(remaining, Slot, proposed, 0, ReferencedGoalSlots(goal),
                goal, slots, out int end) && proposed.Skip(end).All(IsGoalObservation) ? slots : null;
        }

        private static CompanionTaskAttempt PreviousGoalReceipt(TaskJob job, int completedPrefix)
        {
            for (int index = completedPrefix - 1; index >= 0; index--)
                if (NativeGoalSlot(job, index).HasValue)
                    return job.Receipts.LastOrDefault(row => row.StepIndex == index);
            return job.PriorStageReceipt;
        }

        private static IEnumerable<object> TaskStepInputs(CompanionTaskStep step)
        {
            var values = step.Arguments.Values.Concat(step.Each.SelectMany(binding => binding.Values));
            return step.Condition == null ? values : values.Concat(step.Condition.Arguments.Values);
        }

        private static bool ReferencesEarlierGoalSteps(IReadOnlyList<CompanionTaskStep> steps, int offset,
            IReadOnlyList<int?> slots = null, IReadOnlyDictionary<int, CompanionTaskAttempt> settled = null,
            bool includesAdjacentReceipt = false)
        {
            var available = new HashSet<int>(settled == null ? Array.Empty<int>() :
                settled.Where(row => UsableGoalOutput(row.Value)).Select(row => row.Key));
            for (int index = 0; index < steps.Count; index++)
            {
                foreach (var value in TaskStepInputs(steps[index]))
                {
                    if (!(value is string text) || !IsStepReference(text)) continue;
                    if (text == "$previous")
                    {
                        if (!includesAdjacentReceipt && (slots != null || offset + index == 0)) return false;
                        continue;
                    }
                    int slot = Int32.Parse(text.Substring(6), System.Globalization.CultureInfo.InvariantCulture);
                    if (slots == null ? slot >= offset + index : !available.Contains(slot)) return false;
                }
                if (slots?[index] is int output) { available.Add(output); includesAdjacentReceipt = true; }
            }
            return true;
        }

        private static bool UsableGoalOutput(CompanionTaskAttempt receipt) =>
            receipt?.State == "succeeded" && receipt.Value != null;
    }
}
