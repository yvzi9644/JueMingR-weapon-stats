using System;
using System.Globalization;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        partial void RegisterItemUseTaskOperations()
        {
            RegisterTaskOperation("use_item", "Use one matching main-inventory item through its native hand action. " +
                "The task resolves the item again for each distinct step. Named teleport forms use their actual destination.",
                UseTaskItem, CancelTaskItem, new TaskField("item_type", "integer", true, 1, ItemID.Count - 1),
                new TaskField("prefix", "integer", false, 0, Byte.MaxValue));
            RegisterTaskOperation("return_to_spawn",
                "让队友返回自身出生点（self）或明确的世界出生点（world）。默认使用可到达的非消耗道具，必要时使用一瓶回忆药水。item_type 仅用于玩家指定道具。",
                ReturnTaskToSpawn, CancelTaskItem, new TaskField("destination", "string", true, 1, 8, "self", "world"),
                new TaskField("item_type", "integer", false, 1, ItemID.Count - 1));
        }

        private CompanionTaskOutcome UseTaskItem(TaskExecution execution)
        {
            if (execution.State is ItemOnce)
                return TaskOutcome("running", "等原版用物动作和结果。");
            var actor = execution.Actor;
            if (ManualHandBusy(actor))
                return TaskOutcome("waiting", "等队友当前手部动作结束。");
            int type = execution.Number("item_type"), prefix = execution.Number("prefix", -1);
            if (execution.Job.RequireWorldSpawn && ItemTeleportKind(type) == ChatItemTeleport.Home && !NativeHomeIsWorldSpawn(actor.Body))
                return TaskOutcome("failed", "该道具当前会返回床位或队伍出生点，无法确认能到世界出生点。");
            if (execution.Job.ForbidWormhole && type == ItemID.WormholePotion)
                return TaskOutcome("failed", "当前委托禁止使用虫洞药水。");
            var pinned = execution.StepIndex == 0 ? execution.Job.ExactFirstItem : null;
            if (pinned.HasValue && !pinned.Value.Matches(actor.Body.inventory[pinned.Value.Slot]))
                return TaskOutcome("failed", "指定物品来源已变化，本次没有用物。", reason: "stale_item_source");
            if (actor.Supplies.ChatTeleportPending != null && ItemTeleportStyle(ItemTeleportKind(type)) >= 0)
                return TaskOutcome("waiting", "等该队友先前的原版传送完成同步。");
            string reason = null;
            for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
            {
                Item item = actor.Body.inventory[slot];
                if (item.type != type || item.IsAir || prefix >= 0 && item.prefix != prefix || pinned.HasValue && slot != pinned.Value.Slot) continue;
                if (BeginTaskItem(execution, slot, out reason, execution.Job.RequireWorldSpawn)) return TaskItemStarted(item);
            }
            return TaskOutcome("failed", reason ?? "队友实际主背包中没有该物品或前缀。");
        }

        private CompanionTaskOutcome ReturnTaskToSpawn(TaskExecution execution)
        {
            if (execution.State is ItemOnce) return TaskOutcome("running", "正在等待原版出生点传送回执。");
            var actor = execution.Actor;
            if (ManualHandBusy(actor) || actor.Supplies.ChatTeleportPending != null)
                return TaskOutcome("waiting", "等队友当前用物或传送结束。");
            bool world = execution.Text("destination") == "world";
            int requested = execution.Number("item_type");
            string reason = null;
            // Consult live item forms again at admission. A valid bed or a
            // team spawn can make the Home form unsuitable for world spawn.
            bool nativeHomeIsWorld = NativeHomeIsWorldSpawn(actor.Body);
            for (int phase = 0; phase < 2; phase++)
            {
                for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
                {
                    var item = actor.Body.inventory[slot];
                    if (item.IsAir || (phase == 0) == item.consumable ||
                        (requested != 0 ? item.type != requested : item.consumable && item.type != ItemID.RecallPotion)) continue;
                    var kind = ItemTeleportKind(item.type);
                    if (!(world && kind == ChatItemTeleport.WorldSpawn || kind == ChatItemTeleport.Home && (!world || nativeHomeIsWorld))) continue;
                    if (BeginTaskItem(execution, slot, out reason, requireWorldSpawn: world)) return TaskItemStarted(item);
                }
            }
            return TaskOutcome("failed", reason ?? (world ? "队友没有可回世界出生点的道具。床位或队伍出生点可能与世界出生点不同。" :
                "队友的主背包里没有可回自身出生点的道具。"));
        }

        private static bool NativeHomeIsWorldSpawn(Player body) =>
            (body.SpawnX < 0 || body.SpawnY < 0) && !Main.teamBasedSpawnsSeed;

        private static CompanionTaskOutcome TaskItemStarted(Item item) =>
            TaskOutcome("running", "原版手部已受理 " + item.Name + "。");

        private bool BeginTaskItem(TaskExecution execution, int slot, out string reason, bool requireWorldSpawn = false)
        {
            var actor = execution.Actor;
            var item = actor.Body.inventory[slot];
            if (!CanUseItemOnce(actor.Profile.Id, CompanionInventoryArea.Inventory, slot, out reason) ||
                !TryQueueItemOnce(actor, slot, false, out reason)) return false;
            var once = actor.Supplies.Once;
            execution.State = once;
            once.Task = execution;
            once.ChatActivation = execution.Job.Identity.Activation;
            once.ChatDataEpoch = execution.Job.Identity.DataEpoch;
            int type = item.type;
            string name = item.Name;
            once.ChatComplete = (state, message) =>
            {
                bool wrongSpawn = state == "succeeded" && requireWorldSpawn &&
                    ItemTeleportKind(type) != ChatItemTeleport.WorldSpawn && !once.ChatRecallReachedWorldSpawn;
                execution.Settle(TaskOutcome(wrongSpawn ? "partial" : state,
                    name + " · " + message + (wrongSpawn ? "队友实际没有到达世界出生点。" : ""),
                    state == "succeeded" ? 1 : 0, type.ToString(CultureInfo.InvariantCulture),
                    wrongSpawn ? "different_spawn" : null));
            };
            // The native scheduler owns this source snapshot through the
            // observed use or teleport. No model retry may touch it again.
            return true;
        }

        private void CancelTaskItem(TaskExecution execution)
        {
            if (execution.State is ItemOnce command)
                CancelQueuedTaskItem(execution.Actor, command, "已停止任务并撤回尚未开始的用物。");
        }
    }
}
