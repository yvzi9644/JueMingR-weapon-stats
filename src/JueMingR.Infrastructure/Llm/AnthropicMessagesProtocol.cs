using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using JueMingR.Platform.Llm;
using static JueMingR.Infrastructure.Llm.LlmJson;

namespace JueMingR.Infrastructure.Llm
{
    internal sealed class AnthropicMessagesProtocol : LlmProtocol
    {
        private readonly SortedDictionary<int, Block> blocks = new SortedDictionary<int, Block>();
        private readonly bool explainDsml;
        private readonly LlmDsmlText streamFilter;
        private bool started;
        private bool suppressedReplyMarkup;
        private string stopReason;
        private long? uncachedInput, cacheRead, cacheWrite, output;

        public AnthropicMessagesProtocol(bool explainDsml = false)
        {
            this.explainDsml = explainDsml;
            streamFilter = new LlmDsmlText(explainDsml);
        }

        public override bool SuppressedToolMarkup => suppressedReplyMarkup || streamFilter.SuppressedOrPending;

        public override Dictionary<string, object> Encode(LlmConnectionSnapshot connection, LlmConnectionSettings settings, LlmRequest request)
        {
            var messages = new List<object>();
            foreach (LlmMessage entry in request.Messages)
            {
                switch (entry.Kind)
                {
                    case LlmMessageKind.User:
                        messages.Add(Obj("role", "user", "content", entry.Text));
                        break;
                    case LlmMessageKind.Assistant:
                        messages.Add(Obj("role", "assistant", "content", Parse(entry.Turn.WireJson)));
                        break;
                    case LlmMessageKind.ToolResults:
                        messages.Add(Obj("role", "user", "content", entry.Results.Select(result =>
                            Obj("type", "tool_result", "tool_use_id", result.Id, "content", result.Output, "is_error", result.IsError)).ToArray()));
                        break;
                }
            }
            var body = Obj("model", settings.Model, "messages", messages, "stream", settings.Stream);
            if (request.Instructions.Length != 0) body["system"] = request.Instructions;
            SetOptions(body, settings, "max_tokens", "stop_sequences", 4096);
            if (request.Tools.Count != 0)
            {
                body["tools"] = request.Tools.Select(tool => Obj("name", tool.Name,
                    "description", tool.Description, "input_schema", Schema(tool))).ToArray();
                if (request.TextOnly && connection.Endpoint.IdnHost == "api.anthropic.com") body["tool_choice"] = Obj("type", "none");
            }
            if (!string.IsNullOrWhiteSpace(settings.Reasoning))
            {
                if (int.TryParse(settings.Reasoning, NumberStyles.None, CultureInfo.InvariantCulture, out int budget))
                    body["thinking"] = Obj("type", "enabled", "budget_tokens", budget);
                else
                    body["thinking"] = Obj("type", settings.Reasoning);
            }
            return body;
        }

        public override LlmTurn Decode(object response)
        {
            ReadResponseUsage(response);
            ThrowEmbeddedError(response);
            return Finish(Array(Get(response, "content")), Text(response, "stop_reason"));
        }

        public override void ReadResponseUsage(object response) => ReadUsage(Get(response, "usage"), finalOutput: true);

        public override bool Accept(string eventName, string data, Action<string> delta, out LlmTurn turn)
        {
            turn = null;
            object frame = Parse(data);
            ThrowEmbeddedError(frame);
            string type = Text(frame, "type") ?? eventName;
            if (type == "ping") return false;
            if (type == "message_start")
            {
                if (started) throw Protocol();
                started = true;
                ReadUsage(Get(Get(frame, "message"), "usage"), finalOutput: false);
                stopReason = Text(Get(frame, "message"), "stop_reason");
                int offset = 0;
                foreach (object content in Array(Get(Get(frame, "message"), "content")))
                    blocks.Add(offset++, new Block(RequireMap(content)) { Closed = true });
                return false;
            }

            if (!started) throw Incomplete();
            int index = Number(frame, "index");
            if (type == "content_block_start")
            {
                if (index < 0 || index >= 256 || blocks.ContainsKey(index)) throw Protocol();
                var block = new Block(RequireMap(Get(frame, "content_block")));
                blocks.Add(index, block);
                if (block.Type == "tool_use")
                    ObserveCompletion(stopReason, LlmCompletionState.Open, false, blocks.Values.Count(row => row.Type == "tool_use"));
                if (block.Type == "text" && Text(block.Wire, "text") is string visible) delta(streamFilter.Next(visible));
            }
            else if (type == "content_block_delta")
            {
                Block block = OpenBlock(index);
                object update = Get(frame, "delta");
                switch (Text(update, "type"))
                {
                    case "input_json_delta":
                        if (block.Type != "tool_use") throw Protocol();
                        block.ToolJson.Append(Text(update, "partial_json"));
                        break;
                    case "text_delta":
                        if (block.Type != "text") throw Protocol();
                        string text = Text(update, "text");
                        block.Append("text", text);
                        if (text != null) delta(streamFilter.Next(text));
                        break;
                    case "thinking_delta":
                        block.Append("thinking", Text(update, "thinking"));
                        break;
                    case "signature_delta":
                        block.Append("signature", Text(update, "signature"));
                        break;
                    case "citations_delta":
                        var citations = Array(Get(block.Wire, "citations")).ToList();
                        citations.Add(Get(update, "citation"));
                        block.Wire["citations"] = citations;
                        break;
                    default:
                        // Preserve scalar extensions delivered in the content block rather than projecting them into public text.
                        if (Map(update) is Dictionary<string, object> fields)
                            foreach (var field in fields.Where(field => field.Key != "type"))
                                block.Wire[field.Key] = field.Value;
                        break;
                }
            }
            else if (type == "content_block_stop")
            {
                Block block = OpenBlock(index);
                if (block.ToolJson.Length != 0)
                    block.Wire["input"] = RequireMap(Parse(block.ToolJson.ToString()));
                block.Closed = true;
            }
            else if (type == "message_delta")
            {
                stopReason = Text(Get(frame, "delta"), "stop_reason") ?? stopReason;
                ObserveCompletion(stopReason, LlmCompletionState.Open, false, blocks.Values.Count(block => block.Type == "tool_use"));
                ReadUsage(Get(frame, "usage"), finalOutput: true);
            }
            else if (type == "message_stop")
            {
                ObserveAnthropicEnd(stopReason, blocks.Values.Count(block => block.Type == "tool_use"));
                if (Completion.State != LlmCompletionState.Invalid) throw EndedWithoutTools(Completion.State);
                if (blocks.Values.Any(block => !block.Closed)) throw Incomplete();
                delta(streamFilter.Flush());
                turn = Finish(blocks.Values.Select(block => (object)block.Wire).ToArray(), stopReason);
                return true;
            }
            return false;
        }

        private Block OpenBlock(int index)
        {
            if (!blocks.TryGetValue(index, out Block block) || block.Closed) throw Protocol();
            return block;
        }

        private void ReadUsage(object data, bool finalOutput)
        {
            if (Map(data) == null) return;
            uncachedInput = UsageAmount(data, "input_tokens") ?? uncachedInput;
            cacheRead = UsageAmount(data, "cache_read_input_tokens") ?? cacheRead;
            cacheWrite = UsageAmount(data, "cache_creation_input_tokens") ?? cacheWrite;
            if (finalOutput) output = UsageAmount(data, "output_tokens") ?? output;
            // Anthropic counts uncached, read and written input separately.
            // message_start's output is preliminary until a cumulative delta.
            long? input = uncachedInput.HasValue ? uncachedInput + (cacheRead ?? 0) + (cacheWrite ?? 0) : null;
            ObservedUsage = new LlmUsageSample(input, output, cacheRead: cacheRead, cacheWrite: cacheWrite);
        }

        private LlmTurn Finish(object[] content, string reason)
        {
            ObserveAnthropicEnd(reason, content.Count(block => Text(block, "type") == "tool_use"));
            string text = FilterTextBlocks(content.Where(block => Text(block, "type") == "text")
                .Select(block => (RequireMap(block), "text")).ToArray(), explainDsml, out bool suppressed);
            suppressedReplyMarkup = suppressed;
            if (reason != "end_turn" && reason != "tool_use" && reason != "stop_sequence")
                throw EndedWithoutTools(Completion.State);
            var calls = new List<LlmToolCall>();
            foreach (object block in content)
            {
                if (Text(block, "type") != "tool_use") continue;
                object arguments = Get(block, "input");
                calls.Add(Call(Text(block, "id"), Text(block, "name"), Write(arguments), arguments));
            }
            if ((reason == "tool_use") != (calls.Count != 0)) throw InvalidFinish();
            if (text.Length == 0 && calls.Count == 0 && !suppressed) throw Incomplete();
            return CompleteTurn(text, calls, content, suppressed);
        }

        private void ObserveAnthropicEnd(string reason, int count) => ObserveCompletion(reason,
            reason == "max_tokens" ? LlmCompletionState.Truncated :
                reason == "refusal" ? LlmCompletionState.Refused :
                reason == "model_context_window_exceeded" ? LlmCompletionState.ContextWindow :
                reason == "pause_turn" ? LlmCompletionState.Interrupted : LlmCompletionState.Invalid, true, count);

        private sealed class Block
        {
            public Block(Dictionary<string, object> wire) { Wire = wire; }
            public Dictionary<string, object> Wire { get; }
            public string Type => Text(Wire, "type");
            public StringBuilder ToolJson { get; } = new StringBuilder();
            public bool Closed { get; set; }
            public void Append(string name, string text) => Wire[name] = Text(Wire, name) + text;
        }
    }
}
