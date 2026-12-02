using System;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal bool StopChatTask(Guid ownerId, Guid profileId, Guid taskId)
        {
            if (!CanStopTask(ownerId, profileId, taskId) || StopTask(ownerId, profileId, taskId).TaskId != taskId) return false;
            // Stop this task's native control and retire late commands from
            // the current reply without changing persistent behavior options.
            InvalidateChatAction(profileId, "已停止任务及本次回复中尚未执行的指令。");
            return true;
        }

        internal bool CanPauseChatTask(Guid ownerId, Guid profileId, Guid taskId) =>
            actors.TryGetValue(profileId, out var actor) && actor.Profile.OwnerId == ownerId &&
            (actor.TaskWork?.Id == taskId ||
                chats.TryGetValue((ownerId, profileId), out var chat) && chat.Goal?.TaskId == taskId && HasLiveGoal(chat));

        internal bool SetChatTaskPaused(Guid ownerId, Guid profileId, Guid taskId, bool paused)
        {
            if (!CanPauseChatTask(ownerId, profileId, taskId) || !taskLedger.TryGetValue(taskId, out var job)) return false;
            if ((job.Active || actors.TryGetValue(profileId, out var actor) && actor.ContinuousSiteFishing?.Job == job) &&
                PauseTask(job.Identity, taskId, paused).State == "rejected") return false;
            if (chats.TryGetValue((ownerId, profileId), out var chat) && chat.Goal?.TaskId == taskId)
            {
                chat.Goal.PlanningPaused = paused;
                chat.ControlEpoch++;
                if (paused) StopGoalPlan(chat, retry: true);
                else if (chat.Goal.PlanningProblem != null)
                {
                    chat.Goal.Version++;
                    chat.Goal.PlanningProblem = null;
                    chat.Goal.DiagnosticPlanningCount = 0;
                    chat.Goal.PlanPending = true;
                }
                PublishGoalChatState(chat, chat.Goal, CurrentGoalTask(chat, job.View));
            }
            return true;
        }
    }
}
