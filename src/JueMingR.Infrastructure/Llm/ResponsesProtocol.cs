using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Llm;
using static JueMingR.Infrastructure.Llm.LlmJson;

namespace JueMingR.Infrastructure.Llm
{
    internal sealed class ResponsesProtocol : LlmProtocol
    {
        private readonly SortedDictionary<int, object> finishedItems = new SortedDictionary<int, object>();
        private readonly bool explainDsml;
        private readonly LlmDsmlText streamFilter;
        private bool suppressedReplyMarkup;

        public ResponsesProtocol(bool explainDsml = false)
        {
            this.explainDsml = explainDsml;
            streamFilter = new LlmDsmlText(explainDsml);
        }

        public override bool SuppressedToolMarkup => suppressedReplyMarkup || streamFilter.SuppressedOrPending;

        public override Dictionary<string, object> Encode(LlmConnectionSnapshot connection, LlmConnectionSettings settings, LlmRequest request)
        {
            var input = new List<object>();
            foreach (LlmMessage entry in request.Messages)
            {
                switch (entry.Kind)
                {
                    case LlmMessageKind.User:
                        input.Add(Obj("role", "user", "content", entry.Text));
                        break;
                    case LlmMessageKind.Assistant:
                        input.AddRange(Array(Parse(entry.Turn.WireJson)));
                        break;
                    case LlmMessageKind.ToolResults:
                        foreach (LlmToolResult result in entry.Results)
                            input.Add(Obj("type", "function_call_output", "call_id", result.Id, "output", result.Output));
                        break;
                }
            }
            var body = Obj("model", settings.Model, "input", input, "stream", settings.Stream);
            if (request.Instructions.Length != 0) body["instructions"] = request.Instructions;
            // Responses are replayed from memory. Only documented routes get a storage directive;
            // an editable preset or a custom provider speaking Responses is not a capability guarantee.
            bool openAi = IsOfficialRoute(connection, "openai_official_responses", "api.openai.com", "/v1/responses");
            if (openAi || IsOfficialRoute(connection, "openrouter_official_responses", "openrouter.ai", "/api/v1/responses"))
                body["store"] = false;
            if (openAi) body["include"] = new[] { "reasoning.encrypted_content" };
            SetOptions(body, settings, "max_output_tokens", null);
            if (!string.IsNullOrWhiteSpace(settings.Reasoning)) body["reasoning"] = Obj("effort", settings.Reasoning);
            if (request.Tools.Count != 0)
            {
                body["tools"] = request.Tools.Select(tool => Obj("type", "function", "name", tool.Name,
                    "description", tool.Description, "parameters", Schema(tool), "strict", false)).ToArray();
                if (request.TextOnly && connection.Endpoint.IdnHost == "api.openai.com") body["tool_choice"] = "none";
            }
            return body;
        }

        private static bool IsOfficialRoute(LlmConnectionSnapshot connection, string preset, string host, string path) =>
            connection.Preset.Id == preset && connection.Endpoint.Scheme == Uri.UriSchemeHttps &&
            connection.Endpoint.IdnHost == host && connection.Endpoint.Port == 443 &&
            connection.Endpoint.AbsolutePath == path;

        public override LlmTurn Decode(object response) => Finish(response, null);
        public override void ReadResponseUsage(object response) => ObserveUsage(ReadOpenAiUsage(Get(response, "usage"), chat: false));

        public override bool Accept(string eventName, string data, Action<string> delta, out LlmTurn turn)
        {
            turn = null;
            object frame = Parse(data);
            ThrowEmbeddedError(frame);
            string type = Text(frame, "type") ?? eventName;
            switch (type)
            {
                case "response.output_text.delta":
                case "response.refusal.delta":
                    string visible = Text(frame, "delta");
                    if (visible != null) delta(streamFilter.Next(visible));
                    break;
                case "response.output_item.done":
                    int index = Number(frame, "output_index");
                    if (index < 0 || index >= 256 || Get(frame, "item") == null || finishedItems.ContainsKey(index))
                        throw Protocol();
                    finishedItems.Add(index, Get(frame, "item"));
                    ObserveCompletion(null, LlmCompletionState.Open, false,
                        finishedItems.Values.Count(item => Text(item, "type") == "function_call"));
                    break;
                case "response.failed":
                case "response.incomplete":
                    var response = Get(frame, "response");
                    var output = Array(Get(response, "output"));
                    var knownItems = output.Length != 0 ? (IEnumerable<object>)output : finishedItems.Values;
                    ObserveResponsesEnd(response, type == "response.failed" ? "failed" : "incomplete", knownItems);
                    ReadResponseUsage(response);
                    ReadPublicResponseText(knownItems);
                    ThrowEmbeddedError(response);
                    throw EndedWithoutTools(Completion.State);
                case "response.completed":
                    delta(streamFilter.Flush());
                    turn = Finish(Get(frame, "response"), finishedItems);
                    return true;
            }
            return false;
        }

        private LlmTurn Finish(object response, SortedDictionary<int, object> completedItems)
        {
            object[] output = Array(Get(response, "output"));
            ObserveResponsesEnd(response, null, output.Length == 0 && completedItems != null ? completedItems.Values : (IEnumerable<object>)output);
            ReadResponseUsage(response);
            ThrowEmbeddedError(response);
            if (Text(response, "status") != "completed")
            {
                ReadPublicResponseText(output);
                throw EndedWithoutTools(Completion.State);
            }
            if (completedItems != null && completedItems.Count != 0)
            {
                if (output.Length == 0)
                {
                    if (completedItems.Keys.Where((index, position) => index != position).Any()) throw Incomplete();
                    output = completedItems.Values.ToArray();
                }
                else
                {
                    foreach (var item in completedItems)
                    {
                        if (item.Key >= output.Length || Text(output[item.Key], "type") != Text(item.Value, "type") ||
                            Text(output[item.Key], "id") != Text(item.Value, "id"))
                            throw Protocol();
                        // The finalized item may be the only event that carried the encrypted reasoning;
                        // fill omitted properties and reject mismatched identity instead of joining opaque fields.
                        var authoritative = RequireMap(output[item.Key]);
                        foreach (var property in RequireMap(item.Value))
                            if (Get(authoritative, property.Key) == null) authoritative[property.Key] = property.Value;
                    }
                }
            }
            var calls = new List<LlmToolCall>();
            foreach (object item in output)
            {
                string status = Text(item, "status");
                if (status != null && status != "completed") throw Incomplete();
                switch (Text(item, "type"))
                {
                    case "function_call":
                        calls.Add(Call(Text(item, "call_id"), Text(item, "name"), Text(item, "arguments")));
                        break;
                }
            }
            string text = ReadPublicResponseText(output);
            if (output.Any(item => Text(item, "type") == "message" &&
                Array(Get(item, "content")).Any(content => Text(content, "type") == "refusal")))
            {
                ObserveCompletion("refusal", LlmCompletionState.Refused, true, calls.Count);
                throw EndedWithoutTools(Completion.State);
            }
            if (calls.Count == 0 && text.Length == 0 && !suppressedReplyMarkup) throw Incomplete();
            return CompleteTurn(text, calls, output, suppressedReplyMarkup);
        }

        private string ReadPublicResponseText(IEnumerable<object> output)
        {
            var blocks = new List<(Dictionary<string, object> Row, string Field)>();
            foreach (var item in output)
                if (Text(item, "type") == "message")
                    foreach (object content in Array(Get(item, "content")))
                    {
                        string type = Text(content, "type");
                        if (type == "output_text" || type == "refusal")
                            blocks.Add((RequireMap(content), type == "output_text" ? "text" : "refusal"));
                    }
            return FilterTextBlocks(blocks, explainDsml, out suppressedReplyMarkup);
        }

        private void ObserveResponsesEnd(object response, string fallback, IEnumerable<object> output)
        {
            string status = Text(response, "status") ?? fallback;
            string reason = Text(Get(response, "incomplete_details"), "reason");
            string errorCode = Text(Get(response, "error"), "code");
            if (errorCode == "context_length_exceeded" || errorCode == "context_window_exceeded") reason = errorCode;
            ObserveCompletion(reason ?? status, reason == "max_output_tokens" ? LlmCompletionState.Truncated :
                reason == "content_filter" ? LlmCompletionState.Refused :
                reason == "context_length_exceeded" || reason == "context_window_exceeded" ? LlmCompletionState.ContextWindow :
                status == "failed" || status == "cancelled" || status == "incomplete" ? LlmCompletionState.Interrupted :
                LlmCompletionState.Invalid, true, output.Count(item => Text(item, "type") == "function_call"));
        }
    }
}
