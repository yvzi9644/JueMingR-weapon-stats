using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private enum ChatCapabilityKind { Observation, Action, Control, Conditional }

        private sealed class ChatCapability
        {
            internal LlmToolDefinition Tool;
            internal ChatCapabilityKind Kind;
            internal bool Native;
            internal string WriteFlag;
            internal bool VisibleWhileContinuing => Native || Kind == ChatCapabilityKind.Observation || Kind == ChatCapabilityKind.Conditional;
            internal ChatCapabilityKind Effect(IReadOnlyDictionary<string, object> args) => Kind != ChatCapabilityKind.Conditional ? Kind :
                args.TryGetValue(WriteFlag, out var enabled) && Equals(enabled, true) ? ChatCapabilityKind.Action : ChatCapabilityKind.Observation;

            internal string Details(bool continuing = false)
            {
                bool readOnly = Kind == ChatCapabilityKind.Observation || continuing && Kind == ChatCapabilityKind.Conditional;
                string call = readOnly ? ReadInvocation() : WriteInvocation(continuing);
                if (Kind == ChatCapabilityKind.Conditional)
                    call = readOnly ? call + "（" + WriteFlag + "=false 或省略）" :
                        ReadInvocation() + "（" + WriteFlag + "=false 或省略）\n" + WriteInvocation(continuing) + "（写入）";
                return Tool.Name + " · " + LocalTaskLabel(Tool.Name).TrimStart(' ', '·') + " " + Tool.Description +
                    "\n类别：" + Kind + "\n调用结构：" + call +
                    "\n发起调用前按下面的 schema 填齐 arguments 中的 required 字段。没有必填字段时可用空对象。\n" + Tool.SchemaJson +
                    (readOnly ? "\n结果：实际现场或知识查询回执。" :
                        "\n结果：受理或拒绝。游戏效果与完成状态以原生回执为准。");
            }

            private string ReadInvocation() => "find_game {\"kind\":\"" + (Native ? "observe" : "tool") +
                "\",\"operation\":\"" + Tool.Name + "\",\"arguments\":{}}";
            private string WriteInvocation(bool continuing)
            {
                string effect = "\"operation\":\"" + Tool.Name + "\",\"arguments\":{" +
                    (WriteFlag == null ? "" : "\"" + WriteFlag + "\":true") + "}";
                return continuing ? "start_local_task {\"steps\":[{" + effect + "}]}" : "start_local_task {" + effect + "}";
            }
        }

        private Dictionary<string, ChatCapability> chatCapabilities;

        private static ChatCapability Capability(ChatCapabilityKind kind, string name, string description, string fields = "",
            string required = "", string writeFlag = null) =>
            new ChatCapability { Kind = kind, Tool = ChatTool(name, description, fields, required), WriteFlag = writeFlag };

        private IReadOnlyDictionary<string, ChatCapability> ChatCapabilities()
        {
            if (chatCapabilities != null) return chatCapabilities;
            EnsureTaskRegistry();
            var registered = new Dictionary<string, ChatCapability>(StringComparer.Ordinal);
            foreach (var entry in taskOperations.Values)
                registered.Add(entry.Tool.Name, new ChatCapability { Tool = entry.Tool, Native = true,
                    Kind = entry.Observation ? ChatCapabilityKind.Observation : ChatCapabilityKind.Action });
            foreach (var entry in ChatTools.Concat(TaskChatTools).Concat(KnowledgeChatTools).Concat(WorldMemoryTools).Concat(GameSkillTools))
                registered.Add(entry.Tool.Name, entry);
            return chatCapabilities = registered;
        }

        private bool IsReadChatTool(string name) => name != null && ChatCapabilities().TryGetValue(name, out var entry) &&
            (entry.Kind == ChatCapabilityKind.Observation || entry.Kind == ChatCapabilityKind.Conditional);

        private void InvokeChatCapability(ChatCommand command, string operation, IReadOnlyDictionary<string, object> arguments, bool read)
        {
            if (!ChatCapabilities().TryGetValue(operation, out var entry))
            { RejectChatTool(command, "没有登记这项能力，请查看 capabilities 或 details。"); return; }
            if ((entry.Effect(arguments) == ChatCapabilityKind.Observation) != read)
            { RejectChatTool(command, read ? "这项调用会写入游戏状态，请使用 start_local_task。" : "这项能力只读，请使用 find_game。"); return; }
            if (!entry.Native)
            {
                if (!read && command.Run.ResumeGoal != null)
                { RejectChatTool(command, "后台规划只能提交当前目标的原版任务步骤。"); return; }
                // Existing consumers retain their own parameter and native
                // eligibility checks, including the write side of a report.
                if ((operation == "write_world_memory" || operation == "query_world_materials") && !read && !command.Run.Authority.WriteMemory)
                { RejectChatTool(command, ChatAuthority.Denied); return; }
                DispatchChatTool(ForwardChatTool(command, operation, arguments));
                return;
            }
            if (read)
            {
                DispatchChatTaskTool(ForwardChatTool(command, "observe_game", new Dictionary<string, object>
                { ["operation"] = operation, ["arguments"] = arguments }));
                return;
            }
            if (operation == "recall_to_owner" && command.Run.ResumeGoal == null)
            {
                DispatchChatTool(ForwardChatTool(command, "recall_via_owner", arguments));
                return;
            }
            string description = entry.Tool.Description;
            string title = operation == "return_to_spawn" ? "返回出生点" :
                operation == "mine_area" ? "挖掘指定区域" : operation == "fish_at" ? "前往钓鱼" : description.Substring(0, Math.Min(100, description.Length));
            SubmitChatTask(command, TaskIdentity(command.Run.Boundary), title,
                new[] { new CompanionTaskStep(operation, arguments) });
        }
    }
}
