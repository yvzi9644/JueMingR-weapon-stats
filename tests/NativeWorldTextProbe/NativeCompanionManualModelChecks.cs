using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionManualModelChecks
    {
        private const string Order = "你先在原地等一下，再跟着我。";
        private const string StatusQuestion = "当前任务进行到哪里了？";
        private const string ClearedArgument = "清空前的自定义查询标记";
        private static bool SkipAchievement() => false;

        internal static void Run(object context)
        {
            NativeFishingChecks.InitializeNativeEnvironment();
            Terraria.UI.ItemSorting.SetupWhiteLists();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var input = Get(context, "Input");
            var patches = new Harmony("JueMingR.Tests.CompanionManualModel");
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                patches.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeCompanionManualModelChecks), nameof(SkipAchievement)));
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            var fixture = NativeCompanionChatChecks.Attach(host);
            try
            {
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
                Main.leftWorld = Main.topWorld = 0;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.bottomWorld = Main.maxTilesY * 16;
                Main.spawnTileX = 58;
                Main.spawnTileY = 55;
                NativeCompanionCoreLifecycleChecks.PrepareHuman();
                for (int x = 50; x <= 66; x++)
                    for (int y = 48; y <= 61; y++)
                    {
                        Main.tile[x, y].ClearEverything();
                        if (y >= 55) NativeToolsChecks.Tile(x, y, TileID.Dirt);
                    }
                Require((bool)Call(host, "Create", "模型请求证据"), "create the isolated companion");
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(profiles, "IsSaved", id); });
                var profile = ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(row => row.Id == id);
                Require((bool)Call(host, "Join", id), "join the isolated companion");
                var body = (Player)Call(host, "GetBody", id);
                Main.LocalPlayer.Bottom = body.Bottom = new Vector2(58 * 16 + 8, 55 * 16);
                RunRequests(host, profile, fixture.Store, () => NativeCompanionFishingLineChecks.Step(context, input, body, null));
            }
            finally
            {
                fixture.Restore();
                patches.UnpatchAll(patches.Id);
            }
        }

        private static void RunRequests(object host, CompanionProfile profile, NativeCompanionChatChecks.Store store, Action tick)
        {
            var transport = new RecordingTransport();
            var connections = new LlmConnections(LlmPresetCatalog.Load(), store, transport);
            var ordinary = store.Configuration.DefaultId.Value;
            Guid other = Add("openai_official_responses", "probe-b");
            Guid personal = Add("minimax_china_subscription_chat", "MiniMax-M2");
            Guid interactive = Add("bailian_cn_beijing_token_chat", "qwen3-coder-plus");
            Call(host, "ConfigureChat", connections, transport, store);
            NativeQuickItemChecks.Until(() => connections.Enabled);

            Guid Add(string presetId, string model)
            {
                var preset = connections.Presets.Single(entry => entry.Id == presetId);
                Guid id = Guid.NewGuid();
                Guid fakeSecret = Guid.NewGuid();
                var settings = new LlmConnectionSettings
                {
                    DisplayName = model, Model = model, PresetId = presetId, Protocol = preset.Protocol, BaseUrl = preset.BaseUrl,
                    InferencePath = preset.InferencePath, DiscoveryPath = preset.DiscoveryPath, AuthMode = preset.AuthMode,
                    CredentialKind = preset.CredentialKinds.Single(), InputBudget = 24000, MaxModelTurns = 5, MaxToolCalls = 8
                };
                store.Configuration.Connections.Add(id, new LlmStoredConnection(id, settings, fakeSecret));
                store.Configuration.Secrets.Add(fakeSecret, new LlmConnectionSecrets("isolated-placeholder", "", ""));
                return id;
            }

            object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
            CompanionTaskSnapshot Card() => (CompanionTaskSnapshot)GetOptional(View(), "Task");
            void PumpUntil(Func<bool> done) => NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return done(); });
            void Send(string text)
            {
                PumpUntil(() => (bool)Get(View(), "CanSend"));
                var args = new object[] { profile.OwnerId, profile.Id, text, null };
                Require((bool)Call(host, "SendChat", args), "legal player message admitted: " + args[3]);
                PumpUntil(() => !(bool)Get(View(), "IsRunning"));
            }
            void SetDefault(Guid id) => connections.SetDefaultAsync(id).GetAwaiter().GetResult();
            void Bind(Guid? id) => connections.SetBindingAsync(profile.OwnerId, profile.Id, id).GetAwaiter().GetResult();
            LlmConnectionSnapshot Current()
            {
                Require(connections.TryResolve(profile.OwnerId, profile.Id, out var current, out var reason), "fixture connection resolved: " + reason);
                return current;
            }
            CompanionTaskSnapshot Start()
            {
                var current = Current();
                int first = transport.Calls.Count;
                Send(Order);
                var task = Card();
                var requestBatch = transport.Calls.ToArray().Skip(first).ToArray();
                Require(task?.GoalId != Guid.Empty && task?.State == "accepted" && requestBatch.Length >= 3 &&
                    requestBatch.All(exchange => exchange.Endpoint == current.Endpoint && exchange.Connection == current.Id) &&
                    requestBatch.Any(exchange => exchange.Request.Messages.Last().Kind == LlmMessageKind.ToolResults),
                    "same manual commission actually sent its tool backfill and admitted one native stage");
                return task;
            }
            void CompleteFirstStage(CompanionTaskSnapshot task)
            {
                for (int i = 0; i < 24; i++) tick();
                var original = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, (Guid?)task.TaskId);
                Require(original.Attempts.Count(row => row.Operation == "stand_by" && row.State == "succeeded") == 1,
                    "the first native requirement really ran and settled once");
            }
            void NoContinuation(CompanionTaskSnapshot task, int prior, string reason)
            {
                CompleteFirstStage(task);
                PumpUntil(() => ((System.Collections.ICollection)Get(host, "chatRuns")).Count == 0);
                Require(transport.Calls.Count == prior && Card().TaskId == task.TaskId && Card().State == "blocked" &&
                    Card().Detail.Contains(reason), "waiting reason is local and no additional provider exchange starts");
            }
            void Stop(CompanionTaskSnapshot task) => Require((bool)Call(host, "StopChatTask", profile.OwnerId, profile.Id, task.TaskId),
                "retire the isolated task before the next independent case");
            void Clear()
            {
                Require((bool)Call(host, "ClearChat", profile.OwnerId, profile.Id), "clear the isolated history through its owner");
                PumpUntil(() => ((string)Get(View(), "Status")).Contains("已清空"));
            }

            foreach (Guid id in new[] { personal, interactive })
            {
                SetDefault(id);
                var task = Start();
                int prior = transport.Calls.Count;
                NoContinuation(task, prior, "需手动发起请求");
                Clear();
                NoContinuation(task, prior, "需手动发起请求");
                Stop(task);
            }
            Console.WriteLine("PASS both advertised manual policy families: real player tool backfill, native first-step settlement and no background request after completion or clear.");

            SetDefault(ordinary);
            var old = Start();
            int beforeSwitch = transport.Calls.Count;
            SetDefault(other);
            NoContinuation(old, beforeSwitch, "模型连接已变化");
            var newConnection = Current();
            Send(StatusQuestion);
            Send("请再查一次队友任务进度。");
            var newExchanges = transport.Calls.ToArray().Skip(beforeSwitch).ToArray();
            Require(newExchanges.Length >= 4 && newExchanges.All(exchange => exchange.Endpoint == newConnection.Endpoint &&
                exchange.Connection == other && exchange.Request.PlayerText != null && !Contains(exchange.Request, Order) &&
                !Contains(exchange.Request, old.TaskId.ToString("N"))),
                "new B messages and tool backfill omit the old A commission and its receipt identifier");
            Stop(old);

            Bind(ordinary);
            old = Start();
            beforeSwitch = transport.Calls.Count;
            Bind(other);
            NoContinuation(old, beforeSwitch, "模型连接已变化");
            Stop(old);

            Bind(ordinary);
            old = Start();
            var originalIdentity = Current().WireIdentity;
            beforeSwitch = transport.Calls.Count;
            var edited = connections.Edit(ordinary);
            edited.Model = "probe-a-reconfigured";
            connections.SaveAsync(edited).GetAwaiter().GetResult();
            Require(Current().Id == ordinary && Current().WireIdentity != originalIdentity, "the same id really resolves to different settings");
            NoContinuation(old, beforeSwitch, "模型连接已变化");
            Stop(old);

            // A bound A stays eligible when someone only changes the default.
            SetDefault(ordinary);
            var same = Start();
            beforeSwitch = transport.Calls.Count;
            SetDefault(other);
            var bound = Current();
            NativeQuickItemChecks.Until(() => { tick(); return Card()?.TaskId != same.TaskId && Card()?.State == "succeeded"; });
            var continued = transport.Calls.ToArray().Skip(beforeSwitch).ToArray();
            Require(Card().GoalId == same.GoalId && Card().Attempts.Count(row => row.Operation == "follow_owner" && row.State == "succeeded") == 1 &&
                continued.Length >= 1 && continued.All(exchange => exchange.Endpoint == bound.Endpoint &&
                    exchange.Connection == ordinary && exchange.Request.PlayerText == null),
                "the same effective binding may start a real background exchange and finish the native continuation");
            Console.WriteLine("PASS default, bound and same-id effective changes block old requests; B's new progress replies carry no old receipt; unchanged bound A still completes.");

            transport.MarkOldStage = true;
            var cleared = Start();
            transport.MarkOldStage = false;
            beforeSwitch = transport.Calls.Count;
            Clear();
            Require(Card().TaskId == cleared.TaskId && Card().State == "accepted" && transport.Calls.Count == beforeSwitch,
                "clear completed before the first native stage ran or the authorized continuation started");
            CompleteFirstStage(cleared);
            NativeQuickItemChecks.Until(() => { tick(); return Card()?.TaskId != cleared.TaskId && Card()?.State == "succeeded"; });
            PumpUntil(() => ((System.Collections.ICollection)Get(host, "chatRuns")).Count == 0);
            var afterClear = transport.Calls.ToArray().Skip(beforeSwitch).ToArray();
            Require(Card().GoalId == cleared.GoalId &&
                Card().Attempts.Count(row => row.Operation == "follow_owner" && row.State == "succeeded") == 1 &&
                afterClear.Length >= 2 && afterClear[0].Request.Instructions.Contains("follow_owner") &&
                afterClear.Any(exchange => exchange.Request.Messages.Last().Kind == LlmMessageKind.ToolResults) &&
                afterClear.All(exchange => exchange.Endpoint == bound.Endpoint && exchange.Connection == ordinary &&
                    exchange.Request.PlayerText == null && !Contains(exchange.Request, Order) && !Contains(exchange.Request, ClearedArgument)),
                "the same connection completes the original continuation and tool round without the cleared stage id or free text");
            Console.WriteLine("PASS clear before native completion: same-connection continuation and tool backfill omit the cleared stage label and free text.");

            foreach (bool clear in new[] { false, true })
            {
                Bind(ordinary);
                var queued = Start();
                using (var ready = new ManualResetEventSlim())
                using (var release = new ManualResetEventSlim())
                {
                    var handler = new RecordingHandler();
                    using (var http = new LlmHttpTransport(_ =>
                    {
                        ready.Set();
                        if (!release.Wait(8000)) throw new InvalidOperationException("isolated HTTP dispatch gate timed out");
                        return handler;
                    }))
                    {
                        Set(host, "chatTransport", http);
                        try
                        {
                            CompleteFirstStage(queued);
                            Require(ready.Wait(4000), "the production HTTP transport is waiting immediately before network dispatch");
                            var session = ((System.Collections.IDictionary)Get(host, "chats"))[(profile.OwnerId, profile.Id)];
                            var work = (Task)Get(Get(session, "Planner"), "Task");
                            if (clear) Require((bool)Call(host, "ClearChat", profile.OwnerId, profile.Id), "clear the occupied chat generation");
                            else Bind(other);
                            release.Set();
                            Require(Task.WaitAny(new[] { work }, 4000) == 0 && handler.Endpoints.IsEmpty,
                                "selection/clear wins after provider preparation but before the actual HTTP endpoint receives anything");
                            Set(host, "chatTransport", transport);
                            PumpUntil(() => ((System.Collections.ICollection)Get(host, "chatRuns")).Count == 0);
                            if (clear)
                                PumpUntil(() => ((string)Get(View(), "Status")).Contains("已清空"));
                            Stop(queued);
                        }
                        finally
                        {
                            release.Set();
                            Set(host, "chatTransport", transport);
                        }
                    }
                }
            }
            Console.WriteLine("PASS production HTTP dispatch after its own queue: switching or clearing an already prepared request causes zero handler calls.");
        }

        private static bool Contains(LlmRequest request, string marker) => request.Instructions.Contains(marker) ||
            request.Messages.Any(message => (message.Text?.Contains(marker) ?? false) || (message.Turn?.Text?.Contains(marker) ?? false) ||
                (message.Results?.Any(result => result.Output.Contains(marker)) ?? false));

        private static LlmToolCall Tool(string id, string name, params (string Key, object Value)[] fields) =>
            new LlmToolCall(id, name, "{}", Args(fields));

        private static Dictionary<string, object> Args(params (string Key, object Value)[] fields) =>
            fields.ToDictionary(field => field.Key, field => field.Value);

        private sealed class RecordingTransport : ILlmTransport
        {
            internal volatile bool MarkOldStage;
            internal readonly ConcurrentQueue<(Guid Connection, Uri Endpoint, LlmRequest Request)> Calls =
                new ConcurrentQueue<(Guid, Uri, LlmRequest)>();

            public Task<LlmTurn> CompleteAsync(LlmConnectionSnapshot connection, LlmRequest request, Action<string> text, CancellationToken token)
            {
                Calls.Enqueue((connection.Id, connection.Endpoint, request));
                return Task.FromResult(Reply(request));
            }

            private LlmTurn Reply(LlmRequest request)
            {
                var results = request.Messages.Last().Results;
                if (results?.Any(result => result.Id != "fixture-player-meaning") == true)
                    return new LlmTurn("已核对。", Array.Empty<LlmToolCall>(), "{}");
                var stand = Args(("operation", "stand_by"));
                var follow = Args(("operation", "follow_owner"));
                if (request.PlayerText == null)
                    return Tools(Tool("follow", "start_local_task", ("steps", new[] { follow })));
                if (request.PlayerText == Order)
                {
                    if (results == null) return NativeCompanionChatChecks.SemanticGrant(Order, "stand_by", "follow_owner");
                    var observe = Args(("operation", "observe_destinations"), ("arguments", Args(("filter", ClearedArgument))));
                    var stages = new[]
                    {
                        Args(("id", "先等"), ("steps", new[] { stand })),
                        Args(("id", MarkOldStage ? Order : "然后跟随"), ("steps", MarkOldStage ? new[] { observe, follow } : new[] { follow }))
                    };
                    return Tools(Tool("declare", "interpret_goal", ("intent", "plan"), ("subject", "先等再跟随"), ("requirements", stages)),
                        Tool("stand", "start_local_task", ("steps", new[] { stand })));
                }
                return Tools(Tool("status", "find_game", ("kind", "tool"), ("operation", "get_task")));
            }

            private static LlmTurn Tools(params LlmToolCall[] calls) => new LlmTurn("", calls, "{}");
            public Task<IReadOnlyList<LlmModelInfo>> DiscoverAsync(LlmConnectionSnapshot connection, CancellationToken token) =>
                Task.FromResult<IReadOnlyList<LlmModelInfo>>(Array.Empty<LlmModelInfo>());
        }

        private sealed class RecordingHandler : HttpMessageHandler
        {
            internal readonly ConcurrentQueue<Uri> Endpoints = new ConcurrentQueue<Uri>();
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Endpoints.Enqueue(request.RequestUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        }
    }
}
