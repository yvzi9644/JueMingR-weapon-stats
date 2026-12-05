using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JueMingR.Platform.Llm
{
    public interface ILlmTransport
    {
        Task<LlmTurn> CompleteAsync(LlmConnectionSnapshot connection, LlmRequest request,
            Action<string> onText, CancellationToken cancellation);
        Task<IReadOnlyList<LlmModelInfo>> DiscoverAsync(LlmConnectionSnapshot connection, CancellationToken cancellation);
    }

    public enum LlmFailure
    {
        Configuration, Disabled, Authentication, ModelUnavailable, DiscoveryUnavailable, RateLimited,
        Service, Timeout, Incomplete, Protocol, Network, Storage, Balance, Quota, PlanExpired
    }

    public interface ILlmRequestMeter
    {
        long MeasureRequest(LlmConnectionSnapshot connection, LlmRequest request);
    }

    // Errors crossing into UI contain fixed local messages only, never remote error text or exception details.
    public sealed class LlmException : Exception
    {
        public LlmException(LlmFailure failure, string message, int? status = null) : base(message)
        {
            Failure = failure;
            HttpStatus = status;
        }

        public LlmFailure Failure { get; }
        public int? HttpStatus { get; }
    }

    public enum LlmCompletionState { Open, Complete, Truncated, Interrupted, Invalid, Refused, ContextWindow }

    public sealed class LlmCompletion
    {
        public LlmCompletion(string code, LlmCompletionState state, bool endSignal, int structuredCalls)
        {
            Code = code; State = state; EndSignal = endSignal; StructuredCalls = structuredCalls;
        }
        public string Code { get; }
        public LlmCompletionState State { get; }
        public bool EndSignal { get; }
        public int StructuredCalls { get; }
    }

    public sealed class LlmRequest
    {
        public LlmRequest(string instructions, IReadOnlyList<LlmMessage> messages, IReadOnlyList<LlmToolDefinition> tools,
            bool textOnly = false, string playerText = null)
        {
            Instructions = instructions ?? "";
            Messages = Array.AsReadOnly(messages.ToArray());
            Tools = Array.AsReadOnly(tools.ToArray());
            TextOnly = textOnly;
            PlayerText = playerText;
        }

        public string Instructions { get; }
        public IReadOnlyList<LlmMessage> Messages { get; }
        public IReadOnlyList<LlmToolDefinition> Tools { get; }
        // A provider may still emit tools. The runner always enforces this intent locally.
        public bool TextOnly { get; }
        // The live player's words before a local summary is appended.
        public string PlayerText { get; }
        public bool WasSent { get; private set; }
        public LlmUsageSample ReportedUsage { get; private set; }
        // The private encoded-request guard is separate from reported usage.
        public bool ExceedsModelWindow { get; private set; }
        public bool SuppressedToolMarkup { get; private set; }
        public LlmCompletion Completion { get; private set; }
        public string ToolLimitReason { get; private set; }
        public int? AdvertisedToolCount { get; private set; }
        public bool WireToolsDisabled { get; private set; }
        public Action<Action> SendAdmission { private get; set; }

        // The caller's lease covers the synchronous start only. A provider
        // can have its own queue after the chat runner's network lease.
        public T StartSend<T>(Func<T> send)
        {
            if (SendAdmission == null) return send();
            T result = default;
            SendAdmission(() => result = send());
            return result;
        }

        public void MarkSent() => WasSent = true;
        public void ReportUsage(LlmUsageSample usage) => ReportedUsage = usage;
        public void MarkModelWindowExceeded(bool exceeded) => ExceedsModelWindow = exceeded;
        public void ReportSuppressedToolMarkup(bool suppressed) => SuppressedToolMarkup = suppressed;
        public void ReportCompletion(LlmCompletion completion) => Completion = completion;
        public void ReportLocalToolLimit(string reason) => ToolLimitReason = reason;
        public void ReportWireToolCapability(int advertised, bool disabled)
        { AdvertisedToolCount = advertised; WireToolsDisabled = disabled; }
    }

    public enum LlmMessageKind { User, Assistant, ToolResults }

    public sealed class LlmMessage
    {
        private LlmMessage(LlmMessageKind kind, string text, LlmTurn turn, IReadOnlyList<LlmToolResult> results,
            IReadOnlyList<LlmHistoryEntry> recoveryFacts = null)
        {
            Kind = kind;
            Text = text;
            Turn = turn;
            Results = results;
            RecoveryFacts = recoveryFacts == null || recoveryFacts.Count == 0 ? (IReadOnlyList<LlmHistoryEntry>)Array.Empty<LlmHistoryEntry>() :
                Array.AsReadOnly(recoveryFacts.ToArray());
        }

        public LlmMessageKind Kind { get; }
        public string Text { get; }
        public LlmTurn Turn { get; }
        public IReadOnlyList<LlmToolResult> Results { get; }
        // Local receipt provenance. The provider receives only the text.
        public IReadOnlyList<LlmHistoryEntry> RecoveryFacts { get; }
        public static LlmMessage User(string text, IReadOnlyList<LlmHistoryEntry> recoveryFacts = null) =>
            new LlmMessage(LlmMessageKind.User, text, null, null, recoveryFacts);
        public static LlmMessage Assistant(LlmTurn turn) => new LlmMessage(LlmMessageKind.Assistant, null, turn, null);
        public static LlmMessage ToolResults(IReadOnlyList<LlmToolResult> results) =>
            new LlmMessage(LlmMessageKind.ToolResults, null, null, Array.AsReadOnly(results.ToArray()));
    }

    public sealed class LlmTurn
    {
        public LlmTurn(string text, IReadOnlyList<LlmToolCall> toolCalls, string wireJson, string localNotice = null,
            LlmUsageSample usage = null, bool suppressedToolMarkup = false)
        {
            Text = text;
            ToolCalls = Array.AsReadOnly(toolCalls.ToArray());
            WireJson = wireJson;
            LocalNotice = localNotice;
            Usage = usage;
            SuppressedToolMarkup = suppressedToolMarkup;
        }

        public string Text { get; }
        public IReadOnlyList<LlmToolCall> ToolCalls { get; }
        // Only the transport reads this content. Keep it inside the model's current in-memory wire segment.
        public string WireJson { get; }
        public string LocalNotice { get; }
        public LlmUsageSample Usage { get; }
        public bool SuppressedToolMarkup { get; }
    }

    public sealed class LlmToolDefinition
    {
        public LlmToolDefinition(string name, string description, string schemaJson)
        {
            Name = name; Description = description; SchemaJson = schemaJson;
        }

        public string Name { get; }
        public string Description { get; }
        public string SchemaJson { get; }
    }

    public sealed class LlmToolCall
    {
        public LlmToolCall(string id, string name, string argumentsJson, IReadOnlyDictionary<string, object> arguments = null)
        {
            Id = id; Name = name; ArgumentsJson = argumentsJson;
            Arguments = arguments;
        }

        public string Id { get; }
        public string Name { get; }
        public string ArgumentsJson { get; }
        public IReadOnlyDictionary<string, object> Arguments { get; }
    }

    public sealed class LlmToolResult
    {
        public LlmToolResult(string id, string output, bool isError = false, string recoveryFact = null, bool repeated = false,
            bool evidenceChanged = false, string factIdentity = null)
            : this(id, output, isError, recoveryFact, repeated, evidenceChanged, factIdentity, null) { }

        public LlmToolResult(string id, string output, bool isError, string recoveryFact, bool repeated,
            bool evidenceChanged, string factIdentity, string correctionIdentity)
        {
            Id = id; Output = output; IsError = isError;
            RecoveryFact = recoveryFact;
            Repeated = repeated;
            EvidenceChanged = evidenceChanged;
            FactIdentity = factIdentity;
            CorrectionIdentity = correctionIdentity;
        }

        public string Id { get; }
        public string Output { get; }
        public bool IsError { get; }
        public string RecoveryFact { get; }
        public bool Repeated { get; }
        // A trusted observer compared underlying evidence. Public wording can
        // stay the same across two distinct game observations.
        public bool EvidenceChanged { get; }
        // Host-owned identity of a complete operation detail or live observation.
        public string FactIdentity { get; }
        // Host-classified input correction. Each distinct cause can help once.
        public string CorrectionIdentity { get; }
    }

    public enum LlmHistoryPresentation { Direct, Process, Result }

    public sealed class LlmHistoryEntry
    {
        public LlmHistoryEntry(Guid id, string kind, string text, DateTimeOffset time)
            : this(id, kind, text, time, LlmHistoryPresentation.Direct, null)
        { }

        public LlmHistoryEntry(Guid id, string kind, string text, DateTimeOffset time,
            LlmHistoryPresentation presentation, Guid? processId)
        {
            Id = id; Kind = kind; Text = text; Time = time;
            Presentation = presentation; ProcessId = processId;
        }

        public Guid Id { get; }
        public string Kind { get; }
        public string Text { get; }
        public DateTimeOffset Time { get; }
        public LlmHistoryPresentation Presentation { get; }
        public Guid? ProcessId { get; }
    }

    public sealed class LlmConnectionTest
    {
        public LlmConnectionTest(string description, bool success = true)
        {
            Description = description; Success = success;
        }

        public string Description { get; }
        public bool Success { get; }
    }

    public sealed class LlmModelInfo
    {
        public LlmModelInfo(string id, string capability, int? contextWindowTokens = null, int? maximumOutputTokens = null)
        {
            Id = id; Capability = capability;
            ContextWindowTokens = contextWindowTokens > 0 ? contextWindowTokens : null;
            MaximumOutputTokens = maximumOutputTokens > 0 ? maximumOutputTokens : null;
        }

        public string Id { get; }
        public string Capability { get; }
        public int? ContextWindowTokens { get; }
        public int? MaximumOutputTokens { get; }
    }
}
