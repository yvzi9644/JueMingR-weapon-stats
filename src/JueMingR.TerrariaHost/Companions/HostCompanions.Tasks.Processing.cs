using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static readonly Action<Item[], int, int, Player> OpenTaskContainerNative =
            (Action<Item[], int, int, Player>)Delegate.CreateDelegate(typeof(Action<Item[], int, int, Player>),
                AccessTools.Method(typeof(ItemSlot), "TryOpenContainer"));
        private sealed class TaskOpening
        {
            internal int Opened;
            internal readonly Dictionary<int, int> Received = new Dictionary<int, int>();
        }

        private sealed class TaskExtraction
        {
            internal TargetTile Target;
            internal WorldUse Work;
            internal CompanionTaskOutcome Failure;
            internal int Processed;
            internal uint ObservationsUntil;
            internal readonly Dictionary<int, int> PickedUp = new Dictionary<int, int>();
            internal Dictionary<string, TargetTile> ResumeTiles;
        }

        private sealed class ExtractionDrop
        {
            internal TaskExecution Owner;
            internal WorldItem Item;
            internal Player Body;
            internal CompanionConnection Connection;
            internal WorldFileData World;
            internal int Type, Remaining;
        }

        private readonly Dictionary<int, ExtractionDrop> extractionDrops = new Dictionary<int, ExtractionDrop>();

        internal sealed class ExtractionContinuation
        {
            internal CompanionTaskStep Step;
            internal int Iteration;
            internal TargetTile Target;
            internal int SettledBefore;
            internal IReadOnlyDictionary<string, object> RemainingArguments;
            internal Dictionary<string, TargetTile> Tiles;
        }

        private static ExtractionContinuation ResumingExtractionIteration(TaskJob job, int step, int iteration) =>
            step == 0 && job.ExtractionResume is ExtractionContinuation resume &&
                ReferenceEquals(job.Steps[step], resume.Step) && resume.Iteration == iteration &&
                resume.RemainingArguments != null ? resume : null;

        partial void RegisterTaskProcessing()
        {
            RegisterTaskOperation("open_container", "沿原版打开队友背包中的袋、匣或钓鱼箱，按实际数量停止。金锁盒消耗钥匙须明确 allow_key。",
                OpenTaskContainer, null, new TaskField("item_type", "integer", true, 1, ItemID.Count - 1),
                new TaskField("amount", "integer", true, 1, 99999), new TaskField("allow_key", "boolean"));
            RegisterTravelTaskOperation("extract_item", "走到 observe_tiles 返回的原版提炼机，用指定材料提炼，报告确认的耗料与实际匹配的入包产物。",
                ExtractTaskItems, CancelWorldUse, new TaskField("target", required: true, min: 1, max: 64),
                new TaskField("item_type", "integer", true, 1, ItemID.Count - 1), new TaskField("amount", "integer", true, 1, 99999));
            RegisterTaskShimmer();
        }

        private CompanionTaskOutcome ExtractTaskItems(TaskExecution execution)
        {
            var actor = execution.Actor;
            int type = execution.Number("item_type"), amount = execution.Number("amount");
            if (!(execution.State is TaskExtraction work))
            {
                string reference = execution.Text("target");
                TargetTile target;
                var resume = ResumingExtractionIteration(execution.Job, execution.StepIndex, execution.Iteration);
                if (resume != null)
                    target = resume.Target;
                else if (!TryTaskExecutionTile(execution, reference, out target))
                    return TaskOutcome("failed", "指定提炼机的原版位置已无法核对。");
                if (ItemID.Sets.ExtractinatorMode[type] < 0 || !target.Fact.Active ||
                    target.Fact.Type != TileID.Extractinator && target.Fact.Type != TileID.ChlorophyteExtractinator)
                    return TaskOutcome("failed", "指定材料或已观察到的提炼机不符合原版条件。");
                if (actor.Fishing != null) EndFishingActivity(actor);
                execution.State = work = new TaskExtraction { Target = target };
            }
            if (work.Failure is CompanionTaskOutcome failure)
            {
                return TaskOutcome(work.Processed > 0 && failure.State == "failed" ? "partial" : failure.State,
                    failure.Detail, work.Processed);
            }
            if (work.Processed >= amount)
            {
                if (Main.GameUpdateCount < work.ObservationsUntil) return TaskOutcome("waiting", "已处理指定数量，正在观察实际拾取。", work.Processed);
                return TaskOutcome("succeeded", ExtractionReceipt(execution, work), work.Processed);
            }
            if (work.Work == null) work.Work = new WorldUse { Point = work.Target.Point, Before = work.Target.Fact, Operation = "extract" };
            var step = AdvanceWorldUse(execution, work.Work, type, 0);
            if (work.Work.Hand is TaskWorldHand hand && hand.Completed == null)
                hand.Completed = result => RecordExtractionDebit(execution, work, result, amount);
            return work.Processed > 0 && step.State == "failed" ? TaskOutcome("partial", step.Detail, work.Processed) : step;
        }

        private static string ExtractionDebited(int count) => "已确认原版提炼消耗 " + count + " 份材料。";

        private static int ConfirmedExtraction(TaskExecution execution, TaskExtraction work) =>
            work.Processed + (ResumingExtractionIteration(execution.Job, execution.StepIndex, execution.Iteration)?.SettledBefore ?? 0);

        private static string ExtractionReceipt(TaskExecution execution, TaskExtraction work) =>
            ExtractionDebited(ConfirmedExtraction(execution, work)) + (work.PickedUp.Count == 0 ? "" :
                "确认入包：" + String.Join("、", work.PickedUp.Select(entry => Lang.GetItemNameValue(entry.Key) + "×" + entry.Value)) + "。");

        private static CompanionTaskOutcome RetainExtractionDebit(TaskExecution execution, CompanionTaskOutcome result)
        {
            int count = execution.State is TaskExtraction work ? ConfirmedExtraction(execution, work) : 0;
            return count > result.Completed ? TaskOutcome(result.State, result.Detail, count, result.Value, result.Reason) : result;
        }

        private void RecordExtractionDebit(TaskExecution execution, TaskExtraction work, CompanionTaskOutcome result, int amount)
        {
            // Close this unit in the original attempt before another tick
            // can retire the body or reserve the next input. The observation
            // tail holds no unacknowledged debit and never infers a reward
            // from unrelated inventory growth.
            work.Work = null;
            bool active = ReferenceEquals(execution.Job.Current, execution);
            if (result.State == "succeeded")
            {
                work.Processed += result.Completed;
                if (work.Processed >= amount) work.ObservationsUntil = Main.GameUpdateCount + 45;
                execution.Settle(TaskOutcome(active ? "running" : work.Processed >= amount ? "succeeded" : "partial",
                    ExtractionReceipt(execution, work), work.Processed));
            }
            else
            {
                work.Failure = result;
                if (!active || result.State == "unconfirmed") execution.Settle(RetainExtractionDebit(execution, result));
            }
        }

        internal TaskExecution TaskExtractionProductOwner(Player body)
        {
            var actor = Owned(body);
            var hand = actor?.TaskWorldHand;
            return hand?.Operation == "extract" && hand.Submitted && hand.Execution.State is TaskExtraction &&
                hand.NativeAt == Main.GameUpdateCount ? hand.Execution : null;
        }

        internal void ObserveExtractionProductBirth(TaskExecution owner, WorldItem item)
        {
            if (item?.active == true) extractionDrops[item.whoAmI] = new ExtractionDrop
            {
                Owner = owner, Item = item, Body = owner.Actor.Body, Connection = owner.Actor.Connection,
                World = Main.ActiveWorldFileData, Type = item.type, Remaining = item.stack
            };
        }

        internal int ObservedExtractionStack(WorldItem item) => extractionDrops.Count != 0 &&
            extractionDrops.TryGetValue(item.whoAmI, out var drop) && ReferenceEquals(drop.Item, item) ? item.stack : 0;

        internal void DiscardExtractionAttribution(WorldItem item) => extractionDrops.Remove(item.whoAmI);

        private void TrimExtractionDrops()
        {
            if (extractionDrops.Count == 0 || (Main.GameUpdateCount & 127) != 0) return;
            foreach (var slot in extractionDrops.Where(entry => !ExtractionDropCurrent(entry.Value)).Select(entry => entry.Key).ToArray())
                extractionDrops.Remove(slot);
        }

        private bool ExtractionDropCurrent(ExtractionDrop drop) => ReferenceEquals(drop.World, Main.ActiveWorldFileData) && drop.Item.active &&
            drop.Item.type == drop.Type && drop.Item.stack == drop.Remaining && ReferenceEquals(Main.item[drop.Item.whoAmI], drop.Item) &&
            drop.Owner.Job.Identity.WorldSession == session;

        private TaskExecution ExtractionDropOwner(Actor actor, WorldItem item, out int type)
        {
            type = 0;
            if (actor == null || !extractionDrops.TryGetValue(item.whoAmI, out var drop) || drop.Item != item ||
                drop.Owner.Actor != actor || !ReferenceEquals(drop.Body, actor.Body) ||
                !ReferenceEquals(drop.Connection, actor.Connection) || !ReferenceEquals(drop.World, Main.ActiveWorldFileData)) return null;
            var identity = drop.Owner.Job.Identity;
            // Softcore revives the original native player on the same
            // connection. A pickup can credit only the original attempt.
            if (identity.WorldSession != session || identity.OwnerId != actor.Profile.OwnerId ||
                identity.ProfileId != actor.Profile.Id || identity.DataEpoch != actor.Profile.DataEpoch ||
                actor.Generation != identity.Activation && actor.Body.difficulty != 0 ||
                !profiles.OwnsActivation(identity.ProfileId, actor.Generation)) return null;
            type = drop.Type;
            return drop.Owner;
        }

        private void ObserveExtractionPickup(Actor actor, WorldItem item, int before)
        {
            var owner = ExtractionDropOwner(actor, item, out int type);
            if (!(owner?.State is TaskExtraction work)) return;
            var drop = extractionDrops[item.whoAmI];
            int remaining = item.active && !item.IsAir && item.type == drop.Type ? item.stack : 0;
            // A legitimate pickup can consume part of one still pure stack.
            // Cap by the actual original quantity removed from this entity.
            int picked = Math.Min(Math.Max(0, drop.Remaining - remaining), Math.Max(0, CountExtractionInventory(actor, type) - before));
            if (remaining <= 0) extractionDrops.Remove(item.whoAmI);
            else drop.Remaining = remaining;
            if (picked == 0) return;
            work.PickedUp.TryGetValue(type, out int total);
            work.PickedUp[type] = total + picked;
            if (owner.ReceiptIndex < 0 || work.Processed == 0) return;
            var receipt = owner.Job.Receipts[owner.ReceiptIndex];
            owner.Settle(TaskOutcome(receipt.State, ExtractionReceipt(owner, work), receipt.Completed, receipt.Value, receipt.Reason));
        }

        private bool TryReadExtractionPickup(Actor actor, WorldItem item, out int countBefore)
        {
            countBefore = 0;
            if (ExtractionDropOwner(actor, item, out int type) == null) return false;
            if (!ExtractionDropCurrent(extractionDrops[item.whoAmI]))
            {
                DiscardExtractionAttribution(item);
                return false;
            }
            countBefore = CountExtractionInventory(actor, type);
            return true;
        }

        private static int CountExtractionInventory(Actor actor, int type)
        {
            int count = 0;
            // The native pickup may use the four coin slots as well as the
            // ordinary bag. A denomination conversion remains uncredited.
            for (int slot = 0; slot < 54; slot++)
                if (actor.Body.inventory[slot]?.type == type) count += actor.Body.inventory[slot].stack;
            return count;
        }

        private static bool TryTaskExecutionTile(TaskExecution execution, string reference, out TargetTile target)
        {
            target = default;
            return reference != null && (execution.Actor.TaskTiles?.TryGetValue(reference, out target) == true ||
                execution.Job.ExtractionResume?.Tiles?.TryGetValue(reference, out target) == true);
        }

        private static void PreserveExtractionGoalTiles(Actor actor)
        {
            var job = actor.TaskWork;
            if (!actor.Body.dead || actor.Body.difficulty != 0 || job?.GoalId == Guid.Empty ||
                !(job?.Current?.State is TaskExtraction work)) return;
            var inputs = job.Steps.Skip(job.Cursor).SelectMany(TaskStepInputs).OfType<string>();
            var references = inputs.Where(value => !IsStepReference(value)).Concat(
                job.Receipts.Concat(job.PriorGoalReceipts?.Values.AsEnumerable() ?? Enumerable.Empty<CompanionTaskAttempt>())
                    .Where(UsableGoalOutput).Select(receipt => receipt.Value));
            var tiles = new Dictionary<string, TargetTile>(StringComparer.Ordinal);
            foreach (var reference in references)
                if (reference != null && actor.TaskTiles?.TryGetValue(reference, out var target) == true)
                    tiles[reference] = target;
            if (job.ExtractionResume?.Tiles != null)
                foreach (var tile in job.ExtractionResume.Tiles)
                    if (!tiles.ContainsKey(tile.Key)) tiles.Add(tile.Key, tile.Value);
            // These authored references survive only inside the resumed goal.
            // The new activation still verifies the original native tiles.
            work.ResumeTiles = tiles;
        }

        private bool ResumeBoundExtractionGoal(ChatSession chat, ChatGoal goal, TaskJob job, Actor actor, ChatBoundary current)
        {
            var retired = job.RetiredExecution;
            if (goal.Cancelled || !goal.AwaitingBody || !goal.PlanPending || chat.Current != null || actor.TaskWork != null ||
                actor.TaskControlId != Guid.Empty || job.State != "cancelled" || retired?.StepIndex != job.Cursor ||
                !(retired.State is TaskExtraction work) || work.Failure?.State == "unconfirmed" ||
                TaskNativePending(job) || retired.ReceiptIndex >= 0 && job.Receipts[retired.ReceiptIndex].State == "unconfirmed") return false;

            var first = job.Steps[job.Cursor];
            int amount = retired.Number("amount");
            bool finished = work.Processed >= amount;
            // Keep the original node and its output slot. An already debited
            // iteration resumes with its resolved inputs and unpaid amount;
            // subsequent iterations still resolve and test their own inputs.
            int start = job.Cursor;
            int iteration = job.Iteration + (finished ? 1 : 0);
            if (iteration >= TaskRepeats(first)) { start++; iteration = 0; }
            var remaining = job.Steps.Skip(start).ToArray();
            int settledBefore = finished ? 0 : ConfirmedExtraction(retired, work);
            Dictionary<string, object> remainingArguments = null;
            if (settledBefore > 0)
            {
                remainingArguments = retired.Arguments.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
                remainingArguments["amount"] = amount - work.Processed;
            }
            if (remaining.Length == 0)
            {
                goal.AwaitingBody = goal.PlanPending = false;
                goal.Boundary = current;
                job.Cursor = start;
                chat.ControlEpoch++;
                ChangeTask(job, "succeeded", ExtractionDebited(ConfirmedExtraction(retired, work)), true);
                return true;
            }

            var continued = SubmitGoalTaskCore(TaskIdentity(current), job.Title, remaining, job.StepAnchors[start], Guid.NewGuid(), goal.Id,
                job.ForbidWormhole, priorStageReceipt: PreviousGoalReceipt(job, start), goalStepOffset: job.GoalStepOffset + start,
                priorGoalReceipts: GoalOutputSlots(job, start), chatProcess: job.ChatProcess, chatHistoryEpoch: job.ChatHistoryEpoch,
                requireWorldSpawn: job.RequireWorldSpawn, preferObservedShore: job.PreferObservedShore, travelMethod: job.TravelMethod,
                sourcePylon: job.SourcePylon, destinationPylon: job.DestinationPylon, goalOutputMap: job.GoalOutputMap?.Skip(start).ToArray(),
                installGoalAdmission: next =>
                {
                    next.StepAnchors = job.StepAnchors.Skip(start).ToList();
                    // The replacement retains the original iteration index,
                    // so slice the job rows and keep each row's full accounts.
                    next.AccountingEffects = job.AccountingEffects?.Skip(start).ToArray();
                    next.Iteration = iteration;
                    next.ExtractionResume = new ExtractionContinuation
                    {
                        Step = first, Iteration = iteration, Target = work.Target,
                        SettledBefore = settledBefore,
                        RemainingArguments = remainingArguments,
                        Tiles = work.ResumeTiles
                    };
                    actor.Behavior.Navigator.CarryPylonReceipt(job.Id, next.Id);
                    goal.PreviousTasks.Add(job.Id);
                    goal.TaskId = next.Id;
                    goal.Boundary = current;
                    goal.AwaitingBody = goal.PlanPending = false;
                    chat.ControlEpoch++;
                });
            return continued.TaskId != Guid.Empty;
        }

        private CompanionTaskOutcome OpenTaskContainer(TaskExecution execution)
        {
            int type = execution.Number("item_type"), amount = execution.Number("amount");
            var actor = execution.Actor;
            var body = actor.Body;
            if (!ItemID.Sets.OpenableBag[type]) return TaskOutcome("failed", "该物品没有原版右键打开操作。");
            if (!(execution.State is TaskOpening work)) execution.State = work = new TaskOpening();
            if (!FishingHandFree(body) || body.IsStackingItems()) return TaskOutcome("waiting", "等队友结束手中动作后打开。", work.Opened);
            int slot = Enumerable.Range(0, 50).Where(index => body.inventory[index].type == type && body.inventory[index].stack > 0 &&
                !body.inventory[index].favorited && !TaskResourceSlotBlocked(actor, false, CompanionInventoryArea.Inventory, index)).DefaultIfEmpty(-1).First();
            if (slot < 0) return EndTaskOpening(work, "没有更多可打开的指定物品。", work.Opened > 0 ? "partial" : "failed");
            if (type == ItemID.LockBox && (!execution.Flag("allow_key") || !CanSpendTaskContainerKey(actor)))
                return EndTaskOpening(work, "金锁盒需要明确允许且可使用的金钥匙。", work.Opened > 0 ? "partial" : "failed");
            var before = TaskBagAmounts(body);
            int originals = before.TryGetValue(type, out int count) ? count : 0;
            int split = Main.stackSplit;
            bool rightRelease = Main.mouseRightRelease;
            execution.MarkSubmitted();
            try
            {
                using (CompanionHooks.Enter(actor, actor.Aim, inventory: true))
                {
                    Main.mouseItem = new Item();
                    OpenTaskContainerNative(body.inventory, ItemSlot.Context.InventoryItem, slot, body);
                }
            }
            finally { Main.stackSplit = split; Main.mouseRightRelease = rightRelease; actor.Dirty = true; }
            InvalidateItemSources(actor);
            var after = TaskBagAmounts(body);
            after.TryGetValue(type, out int remaining);
            if (remaining != originals - 1)
                return EndTaskOpening(work, "原版未确认消耗一个容器，已停止。", work.Opened > 0 ? "partial" : "failed");
            work.Opened++;
            foreach (var increase in after)
            {
                before.TryGetValue(increase.Key, out int old);
                if (increase.Value <= old) continue;
                work.Received.TryGetValue(increase.Key, out int prior);
                work.Received[increase.Key] = prior + increase.Value - old;
            }
            return work.Opened >= amount ? EndTaskOpening(work, "实际打开指定容器。", "succeeded") :
                TaskOutcome("running", "已打开 " + work.Opened + " 个容器。", work.Opened);
        }

        private bool CanSpendTaskContainerKey(Actor actor)
        {
            var body = actor.Body;
            foreach (var area in new[] { CompanionInventoryArea.Inventory, CompanionInventoryArea.VoidVault })
            {
                if (area == CompanionInventoryArea.VoidVault && !body.useVoidBag()) break;
                var slots = CompanionResources.Items(body, area);
                int count = area == CompanionInventoryArea.Inventory ? 58 : slots.Length;
                for (int slot = 0; slot < count; slot++)
                    if (slots[slot].type == ItemID.GoldenKey && !slots[slot].IsAir)
                        return !slots[slot].favorited && !TaskResourceSlotBlocked(actor, false, area, slot);
            }
            return false;
        }

        private static Dictionary<int, int> TaskBagAmounts(Player body)
        {
            var items = new Dictionary<int, int>();
            for (int i = 0; i < 58; i++)
                if (!body.inventory[i].IsAir)
                {
                    var item = body.inventory[i];
                    items.TryGetValue(item.type, out int count);
                    items[item.type] = count + item.stack;
                }
            return items;
        }

        private static CompanionTaskOutcome EndTaskOpening(TaskOpening work, string reason, string status)
        {
            var results = work.Received.Take(12).Select(entry => Lang.GetItemNameValue(entry.Key) + "×" + entry.Value);
            string text = reason + " 共打开 " + work.Opened + " 个。";
            if (work.Received.Count > 0) text += " 背包已取得 " + String.Join("、", results) + "。";
            return TaskOutcome(status, text, work.Opened);
        }
    }
}
