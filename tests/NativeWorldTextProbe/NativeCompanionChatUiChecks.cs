using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Llm;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using ReLogic.Localization.IME;
using Terraria;
using Terraria.GameInput;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionChatUiChecks
    {
        private static readonly Guid SpecialHistoryId = new Guid("8b96c7dc-fe46-49bb-bcf8-14b8ef5daa7d");
        private const string SpecialHistoryText = "去钓鱼并一直跟随。";
        private const string SpecialProfileName = "专用版检查";
        private static int specialInference, specialDiscovery;

        internal static void WithSpecialTransportSentinel(Action run)
        {
            var outlet = new Harmony("JueMingR.Tests.SpecialColdTransport");
            specialInference = specialDiscovery = 0;
            try
            {
                // Observe the actual transport from before Runtime composition.
                // The simulated connection never makes a real network request.
                outlet.Patch(AccessTools.Method(typeof(LlmHttpTransport), nameof(LlmHttpTransport.CompleteAsync)),
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeCompanionChatUiChecks), nameof(RejectSpecialCompletion))));
                outlet.Patch(AccessTools.Method(typeof(LlmHttpTransport), nameof(LlmHttpTransport.DiscoverAsync)),
                    prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeCompanionChatUiChecks), nameof(RejectSpecialDiscovery))));
                run();
            }
            finally { outlet.UnpatchAll(outlet.Id); }
        }

        private static bool RejectSpecialCompletion(ref Task<LlmTurn> __result)
        {
            Interlocked.Increment(ref specialInference);
            __result = Task.FromException<LlmTurn>(new InvalidOperationException("Unexpected Special inference."));
            return false;
        }

        private static bool RejectSpecialDiscovery(ref Task<IReadOnlyList<LlmModelInfo>> __result)
        {
            Interlocked.Increment(ref specialDiscovery);
            __result = Task.FromException<IReadOnlyList<LlmModelInfo>>(new InvalidOperationException("Unexpected Special discovery."));
            return false;
        }

        internal static void ReadFullColdSeed(object context)
        {
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            var connections = (LlmConnections)Get(host, "ChatConnections");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });
            var profile = ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(item => item.Name == SpecialProfileName);
            NativeQuickItemChecks.Until(() =>
            {
                Call(context, "UpdateRuntime");
                return connections.TryResolve(profile.OwnerId, profile.Id, out _, out _);
            });
            Require(connections.TryResolve(profile.OwnerId, profile.Id, out var bound, out _) &&
                bound.CopySettings().Model == "fixture-local-model", "Full reads the existing isolated model binding");
            NativeQuickItemChecks.Until(() =>
            {
                Call(context, "UpdateRuntime");
                var view = Call(host, "GetChat", profile.OwnerId, profile.Id);
                return ((IEnumerable<LlmHistoryEntry>)Get(view, "Entries"))
                    .Any(entry => entry.Id == SpecialHistoryId && entry.Text == SpecialHistoryText);
            });
            Require(Volatile.Read(ref specialInference) == 0 && Volatile.Read(ref specialDiscovery) == 0,
                "reading the existing isolated data from Full requires no model request");
            Console.WriteLine("PASS Full existing isolated configuration, binding and conversation read through actual package composition with zero transport calls.");
        }

        internal static void RunSpecialCold(object context, bool seed)
        {
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            Require(GetOptional(host, "ChatConnections") == null && GetOptional(host, "chatTransport") == null,
                "Special composes no runtime model settings, discovery, probe, or transport entry");
            string root = Path.Combine(Terraria.Program.SavePath, "composition");
            using (var store = new LlmFileStore(root))
            {
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });
                if (seed)
                {
                    Require((bool)Call(host, "Create", SpecialProfileName), "ordinary character creation remains available in Special");
                    var createdId = (Guid)Get(host, "LastCreatedId");
                    NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(archive, "IsSaved", createdId); });
                }
                var profile = ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(item => item.Name == SpecialProfileName);
                var id = profile.Id;
                if (seed)
                {
                    // Seed through an isolated store without enabling any Special runtime service.
                    var connections = new LlmConnections(LlmPresetCatalog.Load(), store, null);
                    connections.InitializeAsync().GetAwaiter().GetResult();
                    var draft = connections.Edit();
                    connections.ApplyPreset(draft, "ollama_local_chat");
                    draft.BaseUrl = "http://127.0.0.1:1";
                    draft.Model = "fixture-local-model";
                    connections.SaveAndUseAsync(draft, profile.OwnerId, id).GetAwaiter().GetResult();
                    connections.SetEnabledAsync(true).GetAwaiter().GetResult();
                    var history = new LlmHistoryEntry(SpecialHistoryId, "user", SpecialHistoryText, DateTimeOffset.UtcNow);
                    store.SaveHistoryAsync(profile.OwnerId, id, new[] { history }).GetAwaiter().GetResult();
                    Console.WriteLine("SPECIAL COLD seed persisted actor=" + id + " history=" + SpecialHistoryId);
                    return;
                }
                void CheckStoredInputs()
                {
                    using (var check = new LlmFileStore(root))
                    {
                        var config = check.LoadAsync().GetAwaiter().GetResult();
                        Require(config.Enabled && config.Bindings.TryGetValue(Tuple.Create(profile.OwnerId, id), out var connectionId) &&
                            config.Connections.TryGetValue(connectionId, out var connection) && connection.Settings.Model == "fixture-local-model",
                            "the enabled persisted connection and explicit binding survive Special startup");
                    }
                    var entries = store.LoadHistoryAsync(profile.OwnerId, id).GetAwaiter().GetResult();
                    Require(entries.Count == 1 && entries[0].Id == SpecialHistoryId && entries[0].Text == SpecialHistoryText,
                        "the original persisted transcript remains available across Special startup");
                }
                CheckStoredInputs();
                Require((bool)Call(host, "Join", id), "ordinary Special companion joins the world: " + Get(host, "Feedback"));
                NativeQuickItemChecks.Until(() =>
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(context, "UpdateRuntime");
                    return ((IDictionary)Get(host, "actors")).Contains(id);
                });
                var disabledConnections = new LlmConnections(LlmPresetCatalog.Load(), store, null);
                Call(host, "ConfigureChat", disabledConnections, null, store);
                var view = Call(host, "GetChat", profile.OwnerId, id);
                object[] send = { profile.OwnerId, id, SpecialHistoryText, null };
                Require(!(bool)Get(view, "CanSend") && !((IEnumerable)Get(view, "Entries")).Cast<object>().Any() &&
                    !(bool)Call(host, "SendChat", send) && !(bool)Call(host, "RestartChatContext", profile.OwnerId, id) &&
                    !(bool)Call(host, "ClearChat", profile.OwnerId, id) && GetOptional(host, "ChatConnections") == null,
                    "Special rejects direct configuration, resume, send, restart, and clear even with an active companion and saved data");
                var shell = Get(context, "Shell");
                var window = Get(shell, "CompanionUi");
                var state = Get(shell, "State");
                var layoutRenderer = Get(shell, "renderer");
                Call(layoutRenderer, "RefreshResources");
                Call(layoutRenderer, "Prepare", state, 900f, 640f, 1f);
                var area = Get(Get(state, "Layout"), "Viewport");
                Call(window, "Toggle", area);
                Call(window, "SelectProfile", id);
                Call(window, "SelectPage", 2);
                Call(window, "SelectPage", 3);
                Call(window, "PrepareLayout", Matrix.Identity, new Vector2(900, 640));
                var keys = ((IEnumerable)Get(window, "controls")).Cast<object>().Select(control => (string)Get(control, "Key")).ToArray();
                Require(keys.Any(key => key.StartsWith("inventory/", StringComparison.Ordinal)) && new[] { "configuration-general/", "configuration-action/", "configuration-fishing/" }
                    .All(tabKey => keys.Any(key => key.StartsWith(tabKey, StringComparison.Ordinal))) &&
                    !keys.Any(key => key.StartsWith("chat/", StringComparison.Ordinal) || key.StartsWith("model/", StringComparison.Ordinal)) && (int)Get(window, "page") == 0,
                    "Special starts with only ordinary companion entry points and rejects indirect opening of the hidden pages");
                for (int i = 0; i < 32; i++) { NativeQuickItemChecks.BeginWorldStep(); Call(context, "UpdateRuntime"); }
                Require(Volatile.Read(ref specialInference) == 0 && Volatile.Read(ref specialDiscovery) == 0 &&
                    ((IList)Get(host, "chatRuns")).Count == 0 && ((IDictionary)Get(host, "chats")).Count == 0 &&
                    ((IDictionary)Get(host, "taskLedger")).Count == 0,
                    "cold Runtime initialization and pump dispatch no transport and restore no task from existing history");
                CheckStoredInputs();
                Console.WriteLine("SPECIAL COLD existing actor=" + id + " history=" + SpecialHistoryId);
                Console.WriteLine("PASS Special pages and direct guard, active companion, saved history and binding, actual runtime pump with zero chat sessions, tasks and transport calls.");
                // Exercise deletion through the normal runtime bindings phase
                // after verifying the old data was not touched by startup.
                var identity = (long)Get(host, "session");
                Require((bool)Call(host, "DeleteCompanion", profile.OwnerId, id, identity),
                    "explicit ordinary deletion admitted in Special");
                var hotkeys = Get(shell, "hotkeys");
                NativeQuickItemChecks.Until(() =>
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(context, "UpdateRuntime");
                    Call(Get(hotkeys, "CompanionSettings"), "PollDeletions", host, Get(hotkeys, "Bindings"), Guid.Empty);
                    return (bool)Call(archive, "IsDeletionComplete", id);
                });
                using (var afterDeletion = new LlmFileStore(root))
                {
                    var remaining = afterDeletion.LoadAsync().GetAwaiter().GetResult();
                    Require(remaining.Enabled && remaining.Connections.Values.Single().Settings.Model == "fixture-local-model" &&
                        !remaining.Bindings.ContainsKey(Tuple.Create(profile.OwnerId, id)) &&
                        afterDeletion.LoadHistoryAsync(profile.OwnerId, id).GetAwaiter().GetResult().Count == 0 &&
                        Volatile.Read(ref specialDiscovery) == 0 && Volatile.Read(ref specialInference) == 0,
                        "Special explicit deletion clears only the original character history and binding without transport");
                }
                Console.WriteLine("PASS Special explicit deletion, isolated history and binding only.");
            }
        }

        internal static void Draw(object context, ProbeGraphics graphics, string output)
        {
            var host = Get(context, "Companions");
            var window = Get(Get(context, "Shell"), "CompanionUi");
            var layout = Get(Get(Get(context, "Shell"), "State"), "Layout");
            var screen = new Vector2(700, 500);
            var transform = Matrix.Identity;
            void Sample(Vector2 point, bool left, int wheel = 0)
            {
                NativeToolsUiChecks.Mouse(point, left);
                Call(window, "Process", true, new KeyboardState(), point, transform, screen, true, wheel);
            }
            object Control(string key) => ((IEnumerable)Get(window, "controls")).Cast<object>().SingleOrDefault(c =>
                ((string)Get(c, "Key")).StartsWith(key + "/", StringComparison.Ordinal));
            void Open(string key)
            {
                var point = NativeToolsUiChecks.Point(Get(Control(key) ?? throw new InvalidOperationException("Draw control absent: " + key), "Rect"));
                Sample(point, false); Sample(point, true); Sample(point, false);
            }
            void Image(string name) => graphics.Image(Path.Combine(output, "companion-" + name + ".png"), () => Call(window, "Draw"),
                transform, (int)screen.X, (int)screen.Y);
            void Resize(int width, int height, float scale)
            {
                screen = new Vector2(width, height);
                transform = Matrix.CreateScale(scale);
                Call(window, "Prepare", transform, screen);
            }
            void ScrollTo(string key)
            {
                var point = NativeToolsUiChecks.Point(Get(window, "modelScrollView"));
                for (int i = 0; i < 32 && Control(key) == null; i++) Sample(point, false, -120);
            }
            void AssertCompact(string key, string parent, float max)
            {
                var rect = Get(Control(key), "Rect");
                Require((float)Get(rect, "Width") < max && (float)Get(rect, "Width") < (float)Get(Get(window, parent), "Width") / 2,
                    key + " follows its actual text width even on wide screens");
            }
            void SeedChat()
            {
                var view = Get(window, "chatView");
                var now = new DateTimeOffset(2026, 11, 27, 11, 12, 13, TimeSpan.Zero);
                var history = new[]
                {
                    new LlmHistoryEntry(Guid.NewGuid(), "user", "告诉我现在适合在这里钓鱼吗？", now),
                    new LlmHistoryEntry(Guid.NewGuid(), "query", "当前时间：下午 2:13。你在森林，附近有一处水池。", now),
                    new LlmHistoryEntry(Guid.NewGuid(), "assistant", "可以在这处水池钓鱼。**先确认浮标能落到水里。**\n\n- 在岸边站稳，再选用鱼竿。\n- 我可以等你挑好位置再开始。", now),
                    new LlmHistoryEntry(Guid.NewGuid(), "action", "已停止钓鱼，队友会留在原地。", now)
                };
                Set(view, "Entries", history);
                Set(window, "chatOffset", 0f);
                Set(window, "followChat", false);
                Call(window, "PrepareChatPresentation");
            }
            try
            {
                NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Call(window, "Toggle", Get(layout, "Viewport"));
                Call(window, "Prepare", Matrix.Identity, screen);
                Open("model");
                var firstScreen = ((IEnumerable)Get(window, "controls")).Cast<object>().Select(c => (string)Get(c, "Key")).ToArray();
                Require(new[] { "model-provider/", "model-field-base-setup/", "model-field-api-key/", "model-field-model-id/", "model-test-chat/", "model-save-use/" }
                    .All(key => firstScreen.Any(candidate => candidate.StartsWith(key, StringComparison.Ordinal))),
                    "the real 700 by 500 model page draws all first-use controls without scrolling");
                Image("model-narrow");
                Open("model-provider"); Image("model-dropdown-narrow");
                Sample(Vector2.Zero, true); Sample(Vector2.Zero, false);
                Resize(1280, 800, 1f);
                var draft = (LlmConnectionDraft)Get(window, "modelDraft");
                draft.BaseUrl = "https://example.invalid/very/long/custom/provider/service/endpoint/for/the/native/scale/and/text/probe/v1";
                draft.Model = "provider-name/extended-model-identifier-2026-with-a-long-release-suffix";
                Call(window, "Invalidate"); Resize(1280, 800, 1f);
                AssertCompact("model-test-chat", "modelFooterView", 135);
                AssertCompact("model-save-use", "modelFooterView", 145);
                Image("model-medium");
                ScrollTo("model-advanced"); Open("model-advanced");
                Call(window, "ModelFailure", "测试连接未完成", "服务商暂时无法接受请求。请检查地址和模型名称，确认当前账号可以使用该模型，再次尝试。原有连接配置已保留。");
                Resize(1920, 1080, 1.15f);
                Image("model-wide-advanced-error");

                var archive = Get(host, "profiles");
                NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });
                Require((bool)Call(host, "Create", "聊天绘制队友"), "real companion creates the visual chat target");
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Call(archive, "IsSaved", id); });
                Resize(1920, 1080, 1.15f);
                Open("profile:" + id); Open("chat");
                NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "Update", 0UL); Resize(1920, 1080, 1.15f);
                    return !((string)Get(Get(window, "chatView"), "Status") ?? "").Contains("正在读取");
                });
                SeedChat();
                AssertCompact("chat-copy", "chatHistoryView", 100);
                Image("chat-wide");
                Resize(1280, 800, 1f); SeedChat(); Image("chat-medium");
                CheckLongChatLayout(window, graphics);
                Resize(700, 500, 1f); SeedChat(); Image("chat-narrow");
                CheckColdCandidate(context, window, graphics, output);
                CheckDrawContinuity(context, window, graphics, output);
                Resize(960, 640, 1f);
                Call(window, "Toggle", Get(layout, "Viewport")); PrepareTaskPicture();
                Console.WriteLine("PASS original XNA model and chat at 700x500, 1280x800 and 1920x1080 (115%); dropdown, long fields, advanced errors and conversation cards.");

                void PrepareTaskPicture()
                {
                    Resize(960, 640, 1f);
                    NativeCompanionCoreLifecycleChecks.PrepareHuman();
                    Require((bool)Call(host, "Join", id), "the showcased task uses a real joined companion");
                    var body = Call(host, "GetBody", id);
                    var actor = Call(host, "Owned", body);
                    var profile = (CompanionProfile)Get(actor, "Profile");
                    CheckBudgetPicture(profile);
                    var identity = new CompanionTaskIdentity(profile.OwnerId, id, (long)Get(host, "session"), (long)Get(actor, "Generation"), profile.DataEpoch);
                    var anchor = host.GetType().GetMethod("CaptureFishingAnchor", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { Main.LocalPlayer });
                    var need = new CompanionTaskCondition("has_item", new Dictionary<string, object>
                    { ["item_type"] = (int)Terraria.ID.ItemID.TerraBlade, ["quantity"] = 1 }, wait: true, timeoutTicks: 600);
                    var waiting = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "有武器后待命",
                        new[] { new CompanionTaskStep("stand_by", null, condition: need) }, anchor, Guid.NewGuid());
                    Require(waiting.State == "accepted", "condition task enters the real runtime: " + waiting.Detail);
                    CompanionTaskSnapshot Current() => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, null);
                    NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return Current().State == "waiting"; });
                    Resize(960, 640, 1f);
                    Open("profile:" + id); Open("chat");
                    var waitingReason = Current();
                    Require(waitingReason.State == "waiting" && waitingReason.Detail == "当前背包中该物品数量 0。" &&
                        (string)Get(window, "chatTaskReason") == waitingReason.Detail,
                        "default task view renders the original backpack's authoritative zero count without opening details");
                    Image("chat-task-waiting");
                    Open("chat-stop-task:" + waiting.TaskId);
                    var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "在这里等我", new[] { new CompanionTaskStep("stand_by", null) }, anchor, Guid.NewGuid());
                    Require(task.State == "accepted", "task visible in native draw begins in the authoritative accepted state");
                    NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return ((CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, null)).State == "succeeded"; });
                    Resize(960, 640, 1f);
                    Require(Control("chat-stop-task:" + task.TaskId) != null, "an already entered standby remains stoppable in the visible task bar");
                    Require(((string)Get(window, "chatTaskSummary")).StartsWith("待命中", StringComparison.Ordinal), "default view presents the real ongoing stance");
                    Image("chat-task");
                    Open("chat-task-details"); Image("chat-task-detail");
                    bool follows = profile.Behavior.Follow;
                    Open("chat-stop-task:" + task.TaskId);
                    Require(((CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, id, null)).State == "cancelled" &&
                        ((CompanionProfile)Get(actor, "Profile")).Behavior.Follow == follows && Control("chat-stop-task:" + task.TaskId) == null,
                        "the real viewed task stop retires the completed standby and preserves Follow");
                    Console.WriteLine("PASS native rendered task bar, expandable receipt and physical stop after entering standby.");
                }

                void CheckBudgetPicture(CompanionProfile profile)
                {
                    var format = window.GetType().GetMethod("FormatChatTokens", BindingFlags.Static | BindingFlags.NonPublic);
                    string Tokens(long? total, long missing = 0, long count = 1, bool legacy = false) =>
                        (string)format.Invoke(null, new object[] { new LlmUsageTotals(count, missing, total: total), legacy });
                    Require(Tokens(null, 0, 0) == "0 tokens" && Tokens(null, 1) == "—" && Tokens(999) == "999 tokens" &&
                        Tokens(1000) == "1k tokens" && Tokens(1249) == "1.2k tokens" && Tokens(3400000) == "3.4m tokens" &&
                        Tokens(999950) == "1m tokens" && Tokens(999950, 1, 2) == "999.9k+ tokens" && Tokens(1260, 1, 2) == "1.2k+ tokens" &&
                        Tokens(null, count: 0, legacy: true) == "未提供" && Tokens(555, legacy: true) == "555+ tokens",
                        "only the footer abbreviates large totals and never rounds a partial lower bound upward");
                    var fixture = NativeCompanionChatChecks.Attach(host);
                    try
                    {
                        object View() => Call(host, "GetChat", profile.OwnerId, profile.Id);
                        void SendKnown(string text, LlmUsageSample sample)
                        {
                            fixture.Remote.Reply = request => Task.FromResult(new LlmTurn("答复完成。", Array.Empty<LlmToolCall>(),
                                "{\"role\":\"assistant\",\"content\":\"答复完成。\"}", usage: sample));
                            object[] arguments = { profile.OwnerId, profile.Id, text, null };
                            Require((bool)Call(host, "SendChat", arguments), "real Host sends the controlled usage request: " + arguments[3]);
                            NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return !(bool)Get(View(), "IsRunning"); });
                        }
                        NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return (bool)Get(View(), "CanSend"); });
                        SendKnown("说说库存。", new LlmUsageSample(300, 40, cacheRead: 22));
                        var connections = (LlmConnections)Get(host, "ChatConnections");
                        var alternate = connections.Edit();
                        connections.ApplyPreset(alternate, "deepseek_official_chat");
                        alternate.DisplayName = "换用连接"; alternate.Model = "deepseek-next"; alternate.ApiKey = "local-footer-model-test";
                        var originalTransport = Get(connections, "transport");
                        var discovery = new DiscoveryTransport { Next = Task.FromResult<IReadOnlyList<LlmModelInfo>>(new[]
                        { new LlmModelInfo(alternate.Model, "支持文字", 1048576) }) };
                        Set(connections, "transport", discovery);
                        try { connections.DiscoverAsync(alternate, CancellationToken.None).GetAwaiter().GetResult(); }
                        finally { Set(connections, "transport", originalTransport); }
                        connections.SaveAndUseAsync(alternate, profile.OwnerId, profile.Id).GetAwaiter().GetResult();
                        SendKnown("还有用量记录吗？", new LlmUsageSample(190, null, 215, reasoning: 9));
                        Resize(700, 500, 1f); Open("profile:" + profile.Id); Open("chat");
                        var progress = (LlmChatProgress)Get(View(), "Progress");
                        var usage = (LlmChatUsage)Get(View(), "Usage");
                        string Footer() => (string)Get(window, "chatUsageLine");
                        Require(usage.Connections.Count == 2 && progress.LastInputTokens == 190 && progress.ContextWindowTokens == 1048576 &&
                            Footer() == "上次输入 190 / 1m tokens · 总用量 555+ tokens",
                            "actual footer pairs the provider input with the discovered selected model window, preserving the same chat's cumulative sum: " + Footer());
                        void AssertFooterFits()
                        {
                            var rect = Get(window, "chatUsageFooter");
                            var copy = Get(Control("chat-copy-status"), "Rect");
                            var send = Get(Control("chat-send"), "Rect");
                            var measured = Call(window, "MeasureOutlined", Footer(), .65f);
                            Require((float)Get(copy, "Right") < (float)Get(rect, "X") && (float)Get(rect, "Right") < (float)Get(send, "X") &&
                                (float)Get(rect, "Y") == (float)Get(send, "Y") && (float)Get(rect, "Y") > (float)Get(Get(window, "chatDraftRect"), "Bottom") &&
                                (float)Get(rect, "Width") >= (float)Get(measured, "Width") && Control("chat-usage") == null,
                                "the only usage line fits the original footer between copy status and send without a detail control");
                        }
                        AssertFooterFits(); Image("chat-usage-footer-100");
                        Resize(700, 500, 1.15f);
                        AssertFooterFits(); Image("chat-usage-footer-115");
                        Call(host, "RestartChatContext", profile.OwnerId, profile.Id);
                        Resize(700, 500, 1f);
                        Require(Footer().EndsWith("总用量 555+ tokens", StringComparison.Ordinal), "context reset preserves the same chat's cumulative usage");
                        SendKnown("这是没有用量的回包。", null);
                        Resize(700, 500, 1f);
                        Require(Footer() == "上次输入 — / 1m tokens · 总用量 555+ tokens",
                            "a response with no provider usage cannot borrow a previous input value or use the local size estimate: " + Footer());
                        Require((bool)Call(host, "Create", "空用量队友"), "actual roster supplies another independent conversation");
                        var other = (Guid)Get(host, "LastCreatedId");
                        NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Call(archive, "IsSaved", other); });
                        Resize(700, 500, 1f); Open("profile:" + other);
                        Require(Footer().EndsWith("总用量 0 tokens", StringComparison.Ordinal), "selecting another actor immediately shows its actual zero total");
                        Open("profile:" + profile.Id);
                        Call(window, "Close"); Call(window, "Toggle", Get(layout, "Viewport")); Resize(700, 500, 1f);
                        Open("profile:" + profile.Id); Open("chat");
                        Require(Footer().EndsWith("总用量 555+ tokens", StringComparison.Ordinal), "reopening returns to the correct actor's existing total");
                        Resize(960, 640, 1f);
                        Console.WriteLine("PASS actual chat footer: one line at two scales, two connections with a partial cumulative total, actor switch, reopen and context reset.");
                    }
                    finally { fixture.Restore(); }
                }
            }
            finally { Call(window, "Close"); NativeToolsUiChecks.Mouse(Vector2.Zero, false); }
        }

        private static void CheckLongChatLayout(object window, ProbeGraphics graphics)
        {
            const int pixelsWidth = 850, pixelsHeight = 80, left = 12;
            var entries = Get(Get(window, "chatView"), "Entries");
            var sample = String.Concat(Enumerable.Repeat("自动存放ABCjkg 文本  ", 30)) + " https://example.invalid/" + new string('j', 370) + "最后一行";
            var row = new LlmHistoryEntry(Guid.NewGuid(), "query", sample, DateTimeOffset.UtcNow);
            Set(Get(window, "chatView"), "Entries", new[] { row });
            Call(window, "PrepareChatPresentation");
            var block = ((IEnumerable)Get(window, "chatBlocks")).Cast<object>().Single();
            var text = Get(block, "Lines");
            var lines = ((IEnumerable)Get(text, "Lines")).Cast<object>().ToArray();
            var labels = lines.Select(line => Get(line, "Label")).ToArray();
            float width = (float)Get(window, "chatHistoryWidth");
            Require(labels.Length > 3 && String.Concat(labels.Select(label => (string)Get(label, "Text"))) == sample &&
                labels.All(label => (float)Get(Get(label, "Rect"), "Width") <= width + .01f),
                "real-font soft wraps, including a no-space URL, reconstruct the complete content and stay inside the card");
            Require((float)Get(block, "Bottom") - (float)Get(block, "Top") > (float)Get(text, "Height"), "stacked card height includes the last actual row");
            var renderer = Get(window, "renderer");
            var clipType = Get(window, "chatHistoryView").GetType();
            var viewport = Activator.CreateInstance(clipType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 0f, 0f, (float)pixelsWidth, (float)pixelsHeight }, null);
            foreach (var label in new[] { labels[0], labels[1], labels[labels.Length - 1] })
            {
                float offset = (float)Get(Get(label, "Rect"), "Y");
                var labelMethod = renderer.GetType().GetMethod("Label", BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { label.GetType(), typeof(float), typeof(float), typeof(Color?) }, null);
                Action draw = () => labelMethod.Invoke(renderer, new object[] { label, (float)left, 6f - offset, Color.White });
                var pixels = graphics.Pixels(() => Call(renderer, "Pass", Matrix.Identity, viewport, draw), Matrix.Identity, pixelsWidth, pixelsHeight);
                var ink = Enumerable.Range(0, pixels.Length).Where(i => pixels[i].A != 0).ToArray();
                Require(ink.Length > 0 && ink.All(i => i % pixelsWidth >= left - 1 && i % pixelsWidth <= left + Math.Ceiling(width)),
                    "actual XNA glyph and outline pixels remain within the prepared card width at a wrapped line and the last line");
            }
            Set(Get(window, "chatView"), "Entries", entries);
            Call(window, "PrepareChatPresentation");
            Console.WriteLine("PASS original XNA chat layout complete wrapped content, long URL, last row and outlined card pixels.");
        }

        internal static void CheckTaskControls(object context, object host, CompanionProfile first, CompanionProfile second, bool stagedOnly = false)
        {
            var shell = Get(context, "Shell"); var window = Get(shell, "CompanionUi");
            var layout = Get(Get(shell, "State"), "Layout");
            var renderer = Get(shell, "renderer");
            var originalFont = Terraria.GameContent.FontAssets.MouseText;
            var screen = new Vector2(700, 500);
            var ai = Get(window, "aiInput"); var text = Get(ai, "input");
            var imeField = text.GetType().GetField("ime", BindingFlags.Instance | BindingFlags.NonPublic);
            object originalIme = imeField.GetValue(text);
            CompanionTaskSnapshot View(CompanionProfile profile) => (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, null);
            object Control(string key) => ((IEnumerable)Get(window, "controls")).Cast<object>().SingleOrDefault(c =>
                ((string)Get(c, "Key")).StartsWith(key + "/", StringComparison.Ordinal));
            void Sample(Vector2 at, bool left = false, string queue = "", int wheel = 0)
            {
                NativeToolsUiChecks.Mouse(at, left);
                Call(window, "BeforeInput", true);
                Main.keyCount = queue.Length;
                for (int i = 0; i < queue.Length; i++) { Main.keyInt[i] = queue[i]; Main.keyString[i] = queue[i].ToString(); }
                Call(window, "ProcessLayoutInput", true, new KeyboardState(), at, Matrix.Identity, screen, true, wheel);
            }
            Vector2 At(string key) => NativeToolsUiChecks.Point(Get(Control(key) ?? throw new InvalidOperationException("Task fixture control absent: " + key), "Rect"));
            void Click(string key) { var at = At(key); Sample(at); Sample(at, true); Sample(at); }
            void SelectTaskProfile(CompanionProfile profile)
            {
                string key = "profile:" + profile.Id;
                var roster = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().Select(row => row.Id).ToArray();
                int target = Array.IndexOf(roster, profile.Id);
                Require(target >= 0, "the current owner still exposes the task's actual companion profile");
                // Other task cases keep real archived profiles, so the active slots need not start in the visible list.
                for (int remaining = roster.Length; Control(key) == null && remaining > 0; remaining--)
                {
                    int offset = (int)Get(window, "listOffset");
                    Sample(NativeToolsUiChecks.Point(Get(window, "listView")), wheel: target < offset ? 120 : -120);
                    if ((int)Get(window, "listOffset") == offset) break;
                }
                Click(key);
                Require((Guid)Get(window, "selected") == profile.Id, "scrolling and clicking selects the actual task's companion");
            }
            void CheckStaged()
            {
                SelectTaskProfile(first); Click("chat");
                var staged = NativeCompanionChatChecks.Attach(host);
                try
                {
                    object Chat() => Call(host, "GetChat", first.OwnerId, first.Id);
                    CompanionTaskSnapshot Card() => (CompanionTaskSnapshot)Get(Chat(), "Task");
                    object Step(string operation) => new Dictionary<string, object> { ["operation"] = operation };
                    object Stage(string name, object step) => new Dictionary<string, object> { ["id"] = name, ["steps"] = new[] { step } };
                    var stay = Step("stand_by");
                    var plan = new LlmToolCall("plan-ui", "interpret_goal", "{}", new Dictionary<string, object>
                    {
                        ["intent"] = "plan", ["subject"] = "先等再跟随",
                        ["requirements"] = new[] { Stage("先等", stay), Stage("然后跟随", Step("follow_owner")) }
                    });
                    var start = new LlmToolCall("start-ui", "start_local_task", "{}",
                        new Dictionary<string, object> { ["steps"] = new[] { stay } });
                    const string commission = "你先在原地等一下，再跟着我。";
                    staged.Remote.Reply = request => Task.FromResult(request.Tools.Any(tool => tool.Name == "interpret_player_request")
                        ? NativeCompanionChatChecks.SemanticGrant(commission, "stand_by", "follow_owner")
                        : request.Messages.Last().Results?.Any(result => result.Id == "plan-ui") == true
                            ? new LlmTurn("已收到。", Array.Empty<LlmToolCall>(), "{}") : new LlmTurn("", new[] { plan, start }, "{}"));
                    NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return (bool)Get(Chat(), "CanSend"); });
                    Require((bool)Call(host, "SendChat", new object[] { first.OwnerId, first.Id, commission, null }),
                        "the staged goal is admitted through the normal chat message");
                    NativeQuickItemChecks.Until(() => { Call(host, "PumpChat"); return !(bool)Get(Chat(), "IsRunning"); });
                    var stage = Card();
                    Require(stage.State == "accepted" && stage.GoalId != Guid.Empty, "the first stage is an actual accepted native task");
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "PumpTask", Call(host, "Owned", Call(host, "GetBody", first.Id)));
                    Require(View(first).State == "succeeded" && Card().State == "blocked" && Card().TaskId == stage.TaskId,
                        "native stage completed while the same live goal awaits its next plan");
                    Call(window, "PrepareLayout", Matrix.Identity, screen);
                    string pause = "chat-pause-task:" + stage.TaskId;
                    Require((string)Get(Control(pause), "Text") == "暂停任务", "an awaiting goal offers pause");
                    Click("chat-task-details");
                    Click(pause);
                    Call(window, "PrepareLayout", Matrix.Identity, screen);
                    Require(Card().State == "paused" && (string)Get(Control(pause), "Text") == "继续任务",
                        "the same physical button pauses background planning and refreshes its label");
                    var stableDetailLines = Get(window, "chatTaskDetailLines");
                    int layouts = (int)Get(window, "LayoutBuilds");
                    for (int i = 0; i < 60; i++) Call(window, "PrepareLayout", Matrix.Identity, screen);
                    Require((int)Get(window, "LayoutBuilds") == layouts && ReferenceEquals(stableDetailLines, Get(window, "chatTaskDetailLines")),
                        "temporary paused projections retain task details and layout across stable frames");
                    Click(pause);
                    Call(window, "PrepareLayout", Matrix.Identity, screen);
                    Require(Card().TaskId == stage.TaskId && Card().State == "blocked" && (string)Get(Control(pause), "Text") == "暂停任务",
                        "the same button resumes future planning without replaying the completed stage");
                    Click("chat-stop-task:" + stage.TaskId);
                }
                finally { staged.Restore(); }
                Console.WriteLine("PASS real goal toolbar: between-stage pause, stable detail frames, current-state resume without native replay.");
            }
            try
            {
                if (originalFont?.Value == null) FiniteCostChecks.SetCpuFont(8);
                Call(renderer, "RefreshResources");
                Call(renderer, "Prepare", Get(shell, "State"), screen.X, screen.Y, 1f);
                Call(window, "Close"); imeField.SetValue(text, new TextCandidate(imeField.FieldType).GetTransparentProxy());
                NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Call(window, "Toggle", Get(layout, "Viewport"));
                Call(window, "PrepareLayout", Matrix.Identity, screen);
                // Ordinary composition has no model pages. Keep testing the
                // independent task owners and the actual roster selection
                // without manufacturing a chat tab to reach the old toolbar.
                if (!(bool)Get(window, "showCompanionAiPages"))
                {
                    SelectTaskProfile(first);
                    Require(Control("chat") == null && Control("chat-draft") == null,
                        "the ordinary companion window exposes no chat commands");
                    if (!stagedOnly)
                    {
                        var paused = View(first);
                        var finished = View(second);
                        Require(paused.State == "paused" && finished.State == "succeeded" &&
                            paused.TaskId != finished.TaskId, "independent real tasks survive the ordinary UI selection");
                        SelectTaskProfile(second);
                        Call(host, "StopTask", second.OwnerId, second.Id, (Guid?)finished.TaskId);
                        Require(View(second).State == "cancelled" && View(first).TaskId == paused.TaskId &&
                            View(first).State == "paused", "retiring a completed stance does not touch the paused task");
                    }
                    Console.WriteLine("PASS ordinary task roster, historical chat toolbar not present or exercised.");
                    return;
                }
                if (stagedOnly) { CheckStaged(); return; }
                var a = View(first); var b = View(second);
                Require(a.State == "paused" && b.State == "succeeded", "task UI uses independently observed running and completed task states");
                SelectTaskProfile(first); Click("chat"); Click("chat-draft");
                Sample(At("chat-draft"), queue: "任务期间的草稿");
                var editor = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                var editorRect = Get(window, "chatDraftRect");
                var history = Get(window, "chatBlocks");
                int layouts = (int)Get(window, "LayoutBuilds");
                for (int i = 0; i < 60; i++) Call(window, "PrepareLayout", Matrix.Identity, screen);
                Require((int)Get(window, "LayoutBuilds") == layouts, "stable task progress does not rebuild the chat layout");
                var historyOffset = (float)Get(window, "chatOffset");
                Click("chat-task-details");
                var details = ((IEnumerable)Get(Get(window, "chatTaskDetailLines"), "Lines")).Cast<object>()
                    .Select(line => (string)Get(Get(line, "Label"), "Text")).ToArray();
                Require(details.Any(line => line.Contains("第 1 步")) && ReferenceEquals(editor, Get(ai, "Editor")) && editor.Text == "任务期间的草稿" &&
                    editorRect.Equals(Get(window, "chatDraftRect")), "showing real receipts keeps the current editor and its layout");
                Sample(NativeToolsUiChecks.Point(Get(window, "chatHistoryView")), wheel: -120);
                Click("chat-task-details");
                Require((float)Get(window, "chatOffset") == historyOffset && ReferenceEquals(history, Get(window, "chatBlocks")), "task receipt browsing preserves the conversation scroll and cache");
                Click("chat-pause-task:" + a.TaskId);
                Require(View(first).State != "paused", "the task's Continue button releases its native pause");
                Click("chat-pause-task:" + a.TaskId);
                Require(View(first).State == "paused", "the same current task can be paused again");
                SelectTaskProfile(second);
                bool follow = (bool)Get(Get(Call(window, "CurrentProfile"), "Behavior"), "Follow");
                Click("chat-stop-task:" + b.TaskId);
                Require(View(second).State == "cancelled" && View(first).TaskId == a.TaskId && View(first).State == "paused" &&
                    (bool)Get(Get(Call(window, "CurrentProfile"), "Behavior"), "Follow") == follow,
                    "stopping an ongoing stance after completion targets only the selected companion and leaves Follow unchanged");
                Require(Control("chat-stop-task:" + b.TaskId) == null, "retired task no longer offers a stop action");
                Require((bool)Call(host, "SetFishing", second.OwnerId, second.Id, true), "the real manual Fishing mode is available after the task ends");
                Call(window, "PrepareLayout", Matrix.Identity, screen);
                Require(Control("chat-stop-follow") == null, "manual fishing exposes its own action");
                Click("chat-stop-fishing");
                Require(!(bool)Call(host, "IsFishing", second.OwnerId, second.Id), "the manual fishing action stops the actual activity");
                Require((bool)Call(host, "SetManualFollow", second.OwnerId, second.Id, true), "real manual Follow can be resumed");
                NativeQuickItemChecks.Until(() =>
                {
                    Call(host, "Update", 0UL);
                    Call(window, "PrepareLayout", Matrix.Identity, screen);
                    return Control("chat-stop-follow") != null;
                });
                Click("chat-stop-follow");
                Require(Control("chat-stop-follow") == null, "the manual Follow action takes the actual body out of following");
                if (!follow) Call(host, "SetManualFollow", second.OwnerId, second.Id, false);
                SelectTaskProfile(first);
                Require(ReferenceEquals(editor, Get(Get(window, "currentChatDraft"), "Text")), "reselecting the first companion restores its own unsent draft");

                Console.WriteLine("PASS real task toolbar: progress, details, draft and scroll, no steady rebuild, stable owner-selected stop after standby completion, preserved Follow.");
            }
            finally
            {
                Call(window, "Close"); imeField.SetValue(text, originalIme); Main.clrInput(); NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Terraria.GameContent.FontAssets.MouseText = originalFont; Call(renderer, "RefreshResources");
            }
        }

        private sealed class TextCandidate : RealProxy
        {
            internal TextCandidate(Type type) : base(type) { }
            internal string Composition = "";
            internal bool Candidate;
            internal int Toggles;
            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                if (call.MethodName == "Toggle") Toggles++;
                object result = call.MethodName == "get_Composition" ? (object)Composition : call.MethodName == "get_Candidates" ? Candidate : (object)null;
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }

        private static void CheckColdCandidate(object context, object window, ProbeGraphics graphics, string output)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var physical = Get(context, "Input");
            var ai = Get(window, "aiInput");
            var worker = window.GetType().Assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker", true);
            var posted = worker.GetField("postfixContext", flags);
            var layersReady = worker.GetField("f5LayersReady", flags);
            var nativeLayers = typeof(Main).GetField("_gameInterfaceLayers", flags);
            var needsLayers = typeof(Main).GetField("_needToSetupDrawInterfaceLayers", flags);
            object priorContext = posted.GetValue(null), priorReady = layersReady.GetValue(null);
            object priorLayers = nativeLayers.GetValue(Main.instance), priorNeeds = needsLayers.GetValue(Main.instance);
            var shell = Get(context, "Shell");
            bool priorShellLayers = (bool)Get(shell, "LayersReady");
            GameInterfaceLayer playerChat = null, f5Window = null;
            var anchor = typeof(Main).GetField("imePanelAnchor", flags);
            var toggle = typeof(Main).GetField("_imeToggle", flags);
            var platform = typeof(ReLogic.OS.Platform);
            var current = platform.GetField("Current", flags).GetValue(null);
            var collection = platform.GetField("_services", flags).GetValue(current);
            var services = (IDictionary)Get(collection, "_services");
            var serviceType = typeof(IImeService);
            var priorService = services[serviceType];
            var priorAnchor = anchor.GetValue(null);
            var priorPanel = Terraria.GameContent.TextureAssets.SettingsPanel;
            bool priorToggle = (bool)toggle.GetValue(Main.instance), priorWriting = PlayerInput.WritingText;
            int width = Main.screenWidth, height = Main.screenHeight;
            float scale = Main.UIScale;
            string notice = GetOptional(window, "notice") as string;
            var service = new ColdCandidateService();
            var screen = new Vector2(960, 640);

            void Sample(Vector2 at, bool left = false, bool enter = false, bool shift = false, string committed = null)
            {
                var keys = shift ? new KeyboardState(Keys.LeftShift, Keys.Enter) : enter ? new KeyboardState(Keys.Enter) : new KeyboardState();
                Main.CurrentInputTextTakerOverride = null; // Main's outer per-Update reset.
                Call(physical, "BeginUpdate");
                Call(window, "BeforeInput", true);
                NativeToolsUiChecks.Mouse(at, left);
                PlayerInput.WritingText = false; // Original PlayerInput.UpdateInput clears this after mapping.
                Call(physical, "AfterMapping");
                Main.keyState = keys;
                Call(physical, "AfterKeyboardRefresh");
                if (committed != null)
                {
                    Main.keyCount = committed.Length;
                    for (int i = 0; i < committed.Length; i++) { Main.keyInt[i] = committed[i]; Main.keyString[i] = committed[i].ToString(); }
                }
                Call(window, "Process", true, keys, at, Main.UIScaleMatrix, screen, true, 0);
            }

            bool DrawCandidate(string image = null, Rectangle? callerClip = null)
            {
                anchor.SetValue(null, null); // Real Main.Draw clears the previous anchor before drawing the interface.
                using (var target = new RenderTarget2D(graphics.GraphicsDevice, (int)screen.X, (int)screen.Y))
                {
                    var device = graphics.GraphicsDevice;
                    device.SetRenderTarget(target);
                    try
                    {
                        Rectangle nativeScissor = device.ScissorRectangle;
                        device.Clear(Color.Transparent);
                        if (callerClip.HasValue) device.ScissorRectangle = callerClip.Value;
                        Require(playerChat.Draw() && f5Window.Draw(), "actual original Player Chat and registered F5 window layers drew");
                        var anchored = anchor.GetValue(null);
                        device.ScissorRectangle = nativeScissor;
                        device.Clear(Color.Transparent);
                        Main.instance.DrawIMEPanel();
                        device.SetRenderTarget(null);
                        var pixels = new Color[(int)screen.X * (int)screen.Y];
                        target.GetData(pixels);
                        if (anchored == null) return false;
                        var origin = Vector2.Transform((Vector2)Get(anchored, "Position") - new Vector2(0, 32), Main.UIScaleMatrix);
                        var expected = Rectangle.Intersect(new Rectangle(0, 0, (int)screen.X, (int)screen.Y),
                            new Rectangle((int)origin.X, (int)origin.Y, 140, (int)Math.Ceiling(32 * Main.UIScale)));
                        bool candidateInk = false;
                        for (int y = expected.Top; y < expected.Bottom && !candidateInk; y++)
                            for (int x = expected.Left; x < expected.Right; x++)
                                if (pixels[y * (int)screen.X + x].A != 0) { candidateInk = true; break; }
                        if (image != null && candidateInk)
                            using (var stream = File.Open(Path.Combine(output, image), FileMode.CreateNew))
                                target.SaveAsPng(stream, (int)screen.X, (int)screen.Y);
                        return candidateInk;
                    }
                    finally { device.SetRenderTarget(null); }
                }
            }

            try
            {
                Require(GetOptional(ai, "Editor") == null && Main.CurrentInputTextTakerOverride == null,
                    "the first candidate scene starts with no editor, token or committed Han text");
                services[serviceType] = service;
                posted.SetValue(null, context);
                needsLayers.SetValue(Main.instance, true);
                typeof(Main).GetMethod("SetupDrawInterfaceLayers", flags).Invoke(Main.instance, null);
                var registered = (List<GameInterfaceLayer>)nativeLayers.GetValue(Main.instance);
                worker.GetMethod("EnsureF5Layers", flags).Invoke(null, new object[] { registered });
                playerChat = registered.Single(layer => layer.Name == "Vanilla: Player Chat");
                f5Window = registered.Single(layer => layer.Name == "JueMingR: F5 Window");
                Require(registered.IndexOf(playerChat) < registered.IndexOf(f5Window) &&
                    registered[registered.IndexOf(f5Window) + 1].Name == "Vanilla: Cursor", "actual original interface order places player chat before registered F5 and cursor");
                toggle.SetValue(Main.instance, false);
                PlayerInput.WritingText = false;
                Main.clrInput();
                graphics.LoadTexture("SettingsPanel", "Images/UI/Settings_Panel");
                Main.screenWidth = (int)screen.X; Main.screenHeight = (int)screen.Y; Main.UIScale = 1f;
                PlayerInput.CacheOriginalScreenDimensions();
                Call(window, "Prepare", Main.UIScaleMatrix, screen);
                var at = NativeToolsUiChecks.Point(Get(window, "ChatDraftContent"));
                Sample(at); Sample(at, true);
                Require(service.Enables == 0 && GetOptional(ai, "Editor") == null,
                    "mouse down alone does not enable an unconfirmed text target");
                Sample(at);
                var draft = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                Require(draft.Text.Length == 0 && Main.keyCount == 0, "the initial IME attempt is on an empty draft and queue");

                // Simulate the first Windows-side phonetic event in the time between
                // the accepted mouse-up and the next native input sample. The service
                // cannot produce words unless actual Terraria HandleIME enabled it.
                bool coldEnabled = service.IsEnabled;
                bool cold = service.TypePinyin();
                bool coldDraw = DrawCandidate("companion-ime-cold-candidates.png");
                bool coldAnchor = anchor.GetValue(null) != null;
                Sample(at);
                bool warm = service.TypePinyin();
                bool warmDraw = DrawCandidate();
                Console.WriteLine($"CHAT IME cold-after-release enabled={coldEnabled} event={cold} anchor={coldAnchor} pixels={coldDraw}; after-next-input event={warm} pixels={warmDraw}; real HandleIME enables={service.Enables}");
                Require(cold && coldDraw && warm && warmDraw && service.Enables == 1,
                    "first phonetic event after the accepted click reaches enabled native IME and shows its actual candidate panel before another sample");
                service.CandidatesVisible = false;
                Sample(at);
                Require(!DrawCandidate() && anchor.GetValue(null) != null && service.CompositionString == "ni" && service.CandidateCount == 2,
                    "an original composition with available entries does not imply a visible candidate list");
                service.CandidatesVisible = true;
                service.CandidateLimit = 0;
                Require(!DrawCandidate(), "the final original renderer also needs a nonempty candidate list");
                service.CandidateLimit = 2;
                Main.UIScale = 1.2f; PlayerInput.CacheOriginalScreenDimensions();
                Call(window, "Prepare", Main.UIScaleMatrix, screen);
                var title = Get(window, "titleBar");
                var startDrag = new Vector2((float)Get(title, "X") + 12, (float)Get(title, "Y") + (float)Get(title, "Height") / 2);
                Sample(startDrag); Sample(startDrag, true);
                Sample(startDrag + new Vector2(8, -10), true); Sample(startDrag + new Vector2(8, -10));
                Require(ReferenceEquals(draft, Get(ai, "Editor")) && service.Enables == 1 && DrawCandidate(),
                    "title drag at 120% preserves the current composition, edit owner and a final native candidate by the moved field");
                var content = Get(window, "ChatDraftContent");
                int contentTop = (int)Math.Ceiling((float)Get(content, "Y") * Main.UIScaleMatrix.M22 + Main.UIScaleMatrix.M42);
                Require(DrawCandidate(callerClip: new Rectangle(0, contentTop + 5, (int)screen.X, (int)screen.Y - contentTop - 5)),
                    "at 120% the original candidate still follows a partly clipped, visibly drawn caret");
                Require(!DrawCandidate(callerClip: new Rectangle(0, 0, (int)screen.X, contentTop - 1)) && anchor.GetValue(null) == null,
                    "a fully clipped field cannot retain a candidate anchor in the original layer pass");
                at = NativeToolsUiChecks.Point(Get(window, "ChatDraftContent"));
                Set(window, "notice", null);
                Sample(at, enter: true);
                service.Confirm();
                Sample(at, enter: true, committed: "你\r");
                Sample(at, enter: true, committed: "\r");
                Require(draft.Text == "你" && GetOptional(window, "notice") == null,
                    "candidate confirmation inserts once and the held key never attempts send");
                Sample(at);
                Sample(at, enter: true, committed: "\r");
                Require(draft.Text == "你" && GetOptional(window, "notice") != null,
                    "fresh Enter reaches send and the intentionally unconfigured model keeps the draft");
                int afterSendEnables = service.Enables;
                Require(service.TypePinyin(), "rejected keyboard send immediately accepts composition");
                Main.CurrentInputTextTakerOverride = null;
                Call(physical, "BeginUpdate");
                Main.keyCount = 1; Main.keyInt[0] = '尾'; Main.keyString[0] = "尾";
                Require(DrawCandidate() && service.Enables == afterSendEnables && Main.keyCount == 1,
                    "skipped input followed by original PlayerChat and candidate Draw preserves anchor, service and queue");
                service.Confirm(); Main.clrInput();
                Sample(at);
                Sample(at, shift: true, committed: "\r");
                Require(draft.Text == "你\n", "a separate Shift+Enter still inserts a newline");
                draft.SelectAll(); draft.DeleteSelection(); draft.AcceptBaseline("");
                Sample(Vector2.Zero); Sample(Vector2.Zero, true); Sample(Vector2.Zero);
                int reads = service.Reads;
                Require(!service.IsEnabled && Main.CurrentInputTextTakerOverride == null && !DrawCandidate(),
                    "leaving the editor relinquishes the native service and anchor");
                Sample(Vector2.Zero); DrawCandidate();
                Require(service.Reads == reads, "idle chat after editing does not poll the native IME service");
            }
            finally
            {
                Call(ai, "End", true);
                posted.SetValue(null, priorContext); layersReady.SetValue(null, priorReady);
                nativeLayers.SetValue(Main.instance, priorLayers); needsLayers.SetValue(Main.instance, priorNeeds);
                Set(shell, "LayersReady", priorShellLayers);
                if (priorService == null) services.Remove(serviceType); else services[serviceType] = priorService;
                anchor.SetValue(null, priorAnchor); toggle.SetValue(Main.instance, priorToggle);
                Terraria.GameContent.TextureAssets.SettingsPanel = priorPanel;
                Main.screenWidth = width; Main.screenHeight = height; Main.UIScale = scale;
                PlayerInput.WritingText = priorWriting; Main.clrInput(); Set(window, "notice", notice);
                PlayerInput.CacheOriginalScreenDimensions();
            }
        }

        private sealed class ColdCandidateService : IImeService
        {
            private bool composing;
            internal int Enables, Reads;
            internal string FinalOnDisable;
            internal bool CandidatesVisible = true;
            internal uint CandidateLimit = 2;
            public bool IsEnabled { get; private set; }
            public string CompositionString { get { Reads++; return composing ? "ni" : ""; } }
            public bool IsCandidateListVisible { get { Reads++; return composing && CandidatesVisible; } }
            public uint? SelectedCandidate => composing ? (uint?)0 : null;
            public uint CandidateCount => composing ? CandidateLimit : 0u;
            public string GetCandidate(uint index) => index == 0 ? "你" : "尼";
            public void Enable() { IsEnabled = true; Enables++; }
            public void Disable()
            {
                IsEnabled = false;
                composing = false;
                if (FinalOnDisable == null) return;
                foreach (char character in FinalOnDisable)
                {
                    Main.keyInt[Main.keyCount] = character;
                    Main.keyString[Main.keyCount++] = character.ToString();
                }
                FinalOnDisable = null;
            }
            public void AddKeyListener(Action<char> listener) { }
            public void RemoveKeyListener(Action<char> listener) { }
            public void Dispose() { }
            internal bool TypePinyin() => composing = IsEnabled;
            internal void Confirm() => composing = false;
        }

        private static void WithNativeEditingService(object window, Action<ColdCandidateService> check)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var ai = Get(window, "aiInput");
            var text = Get(ai, "input");
            var ime = text.GetType().GetField("ime", flags);
            var originalIme = ime.GetValue(text);
            var priorMain = Main.instance;
            if (priorMain == null)
            {
                Main.instance = (Main)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Main));
                GC.SuppressFinalize(Main.instance);
            }
            var toggle = typeof(Main).GetField("_imeToggle", flags);
            var platform = typeof(ReLogic.OS.Platform);
            var current = platform.GetField("Current", flags).GetValue(null);
            var collection = platform.GetField("_services", flags).GetValue(current);
            var services = (IDictionary)Get(collection, "_services");
            var type = typeof(IImeService);
            var originalService = services[type];
            bool originalToggle = (bool)toggle.GetValue(Main.instance), originalWriting = PlayerInput.WritingText;
            var service = new ColdCandidateService();
            Call(ai, "End", true);
            try
            {
                var adapter = text.GetType().GetNestedType("NativeIme", BindingFlags.NonPublic);
                ime.SetValue(text, Activator.CreateInstance(adapter, nonPublic: true));
                services[type] = service;
                toggle.SetValue(Main.instance, false);
                PlayerInput.WritingText = false;
                Main.clrInput();
                check(service);
            }
            finally
            {
                Call(ai, "End", true);
                if (originalService == null) services.Remove(type); else services[type] = originalService;
                toggle.SetValue(Main.instance, originalToggle);
                PlayerInput.WritingText = originalWriting;
                ime.SetValue(text, originalIme);
                Main.instance = priorMain;
                Main.clrInput();
            }
        }

        private static void CheckDrawContinuity(object context, object window, ProbeGraphics graphics, string output)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var physicalInput = Get(context, "Input");
            var ai = Get(window, "aiInput"); var text = Get(ai, "input");
            var imeField = text.GetType().GetField("ime", fields); var originalIme = imeField.GetValue(text);
            var ime = new TextCandidate(imeField.FieldType);
            var nativeAnchor = typeof(Main).GetField("imePanelAnchor", fields);
            var foreground = Get(physicalInput, "foregroundWindow");
            float scale = Main.UIScale; int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight;
            var screen = new Vector2(960, 640);
            void Prepare() => Call(window, "Prepare", Main.UIScaleMatrix, screen);
            object Rect(string key) => Get(((IEnumerable)Get(window, "controls")).Cast<object>().SingleOrDefault(c =>
                ((string)Get(c, "Key")).StartsWith(key + "/", StringComparison.Ordinal)) ?? throw new InvalidOperationException("IME fixture field absent: " + key), "Rect");
            void Sample(Vector2 at, bool left = false, Keys[] keys = null, string press = null)
            {
                keys = keys ?? Array.Empty<Keys>();
                NativeQuickItemChecks.Sample(physicalInput, keys);
                NativeToolsUiChecks.Mouse(at, left);
                Call(window, "BeforeInput", true);
                if (press != null)
                {
                    Main.keyCount = press.Length;
                    for (int i = 0; i < press.Length; i++) { Main.keyInt[i] = press[i]; Main.keyString[i] = press[i].ToString(); }
                }
                Call(window, "Process", true, new KeyboardState(keys), at, Main.UIScaleMatrix, screen, true, 0);
            }
            void Click(Vector2 at) { Sample(at); Sample(at, true); Sample(at); }
            Color[] Draw(Rectangle? restrict = null)
            {
                nativeAnchor.SetValue(null, null);
                return graphics.Pixels(() =>
                {
                    var device = graphics.GraphicsDevice;
                    var prior = device.ScissorRectangle;
                    if (restrict.HasValue) device.ScissorRectangle = restrict.Value;
                    try { Call(window, "Draw"); }
                    finally { if (restrict.HasValue) device.ScissorRectangle = prior; }
                }, Main.UIScaleMatrix, (int)screen.X, (int)screen.Y);
            }
            Vector2 Anchor() => (Vector2)Get(nativeAnchor.GetValue(null) ?? throw new InvalidOperationException("Native IME anchor missing"), "Position");
            Rectangle Crop(object rect)
            {
                var a = Vector2.Transform(new Vector2((float)Get(rect, "X"), (float)Get(rect, "Y")), Main.UIScaleMatrix);
                var b = Vector2.Transform(new Vector2((float)Get(rect, "Right"), (float)Get(rect, "Bottom")), Main.UIScaleMatrix);
                return new Rectangle((int)Math.Ceiling(a.X), (int)Math.Ceiling(a.Y), (int)Math.Floor(b.X) - (int)Math.Ceiling(a.X),
                    (int)Math.Floor(b.Y) - (int)Math.Ceiling(a.Y));
            }
            bool SameCrop(Color[] a, Color[] b, Rectangle area)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left; x < area.Right; x++)
                        if (a[y * (int)screen.X + x] != b[y * (int)screen.X + x]) return false;
                return true;
            }
            void CheckDraftGeometry(float uiScale)
            {
                Main.UIScale = uiScale; Prepare();
                var field = Rect("chat-draft"); var content = Get(window, "ChatDraftContent");
                float originX = (float)Get(content, "X"), originY = (float)Get(content, "Y");
                var at = new Vector2(originX, originY + 3);
                Click(Vector2.Zero);
                var placeholder = Draw();
                string scaleName = uiScale == 1f ? "100" : "115";
                void DraftPicture(string variant) => graphics.Image(Path.Combine(output, "companion-chat-draft-" + variant + "-" + scaleName + ".png"),
                    () => Call(window, "Draw"), Main.UIScaleMatrix, (int)screen.X, (int)screen.Y);
                DraftPicture("placeholder");
                Click(at);
                var buffer = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                var empty = Draw();
                void Replace(string value)
                {
                    buffer.SelectAll();
                    int capacity = Math.Min(Main.keyInt.Length, Main.keyString.Length);
                    for (int start = 0; start < value.Length; start += capacity)
                        Sample(at, press: value.Substring(start, Math.Min(capacity, value.Length - start)));
                    if (value.Length == 0) { buffer.DeleteSelection(); Prepare(); }
                }
                var font = graphics.Font;
                const float glyphScale = .76f;
                var sample = Enumerable.Range(33, 94).Select(c => (char)c).Concat("你好，世界ＭｅＢ正方Ｔ·；？！关大小开语");
                var widths = sample.Select(c => new { Glyph = c, Gap = Math.Abs(font.CharacterSpacing + font.GetCharacterMetrics(c).KernedWidth - font.MeasureString(c.ToString()).X) });
                var widest = widths.OrderByDescending(g => g.Gap).First();
                string mixed = "输入消息：你好，世界 MiW " + (widest.Gap > .05f ? new string(widest.Glyph, 8) : "") + " ";
                if (uiScale == 1f)
                    Console.WriteLine("CHAT FONT original MouseText continuation max tested metric gap=" + widest.Gap + " glyph=" + widest.Glyph + " spacing=" + font.CharacterSpacing);
                Replace(mixed);
                Require(buffer.Text == mixed && buffer.Caret == mixed.Length, "original input commits mixed text and both trailing spaces at the true logical end");
                var typed = Draw();
                DraftPicture("typed");
                float firstCaret = Anchor().X;
                var crop = Crop(field);
                int FirstInk(Color[] ink)
                {
                    int innerLeft = Crop(content).Left;
                    for (int y = crop.Top + 2; y < crop.Top + 29; y++)
                        for (int x = innerLeft + 4; x < innerLeft + 48; x++)
                        {
                            int index = y * (int)screen.X + x;
                            if (ink[index] != empty[index] && ink[index].R >= 120 && ink[index].G >= 120) return y - crop.Top;
                        }
                    throw new InvalidOperationException("Chat first-line ink not found");
                }
                int placeholderTop = FirstInk(placeholder), typedTop = FirstInk(typed);
                Require(placeholderTop >= 9 * uiScale && typedTop >= 9 * uiScale && Math.Abs(placeholderTop - typedTop) <= 3,
                    "original XNA first-line ink shares the inset for placeholder and typed text: " + placeholderTop + " / " + typedTop);
                Console.WriteLine("CHAT DRAFT top ink ui=" + uiScale + " placeholder=" + placeholderTop + " typed=" + typedTop);
                var chatLayout = Get(window, "chatDraftLayout");
                var lines = (IList)Get(chatLayout, "Lines");
                var size = Get(Get(lines[0], "Label"), "TextSize");
                float nativeOrigin = originX - (float)Get(size, "OffsetX");

                // A second, independent native draw projects the next glyph
                // after the committed line. Read ink rather than using CaretX.
                // Subtract the chosen glyph's known line-start adjustment.
                var batch = (SpriteBatch)Get(graphics, "batch");
                const char marker = 'H';
                Color[] Reference(string textValue) => graphics.Pixels(() =>
                    batch.DrawString(font, textValue, new Vector2(100, 100), Color.White, 0f, Vector2.Zero, glyphScale, SpriteEffects.None, 0f),
                    Main.UIScaleMatrix, (int)screen.X, (int)screen.Y);
                int InkLeft(Color[] a, Color[] b)
                {
                    for (int x = 85; x < (int)screen.X - 12; x++)
                        for (int y = 89; y < 170; y++)
                            if (a[y * (int)screen.X + x] != b[y * (int)screen.X + x]) return x;
                    throw new InvalidOperationException("Native glyph did not draw a discriminator pixel");
                }
                var metric = font.GetCharacterMetrics(marker);
                float markerAdjustment = (font.CharacterSpacing + metric.KernedWidth - metric.KernedWidthOnNewLine) * glyphScale;
                float actualScale = Main.UIScaleMatrix.M11;
                float Pen(string value) => (InkLeft(Reference(value + marker), Reference(value)) - InkLeft(Reference(marker.ToString()), Reference(""))) / actualScale - markerAdjustment;
                float end = Pen(mixed);
                float isolated = buffer.Boundaries.Zip(buffer.Boundaries.Skip(1), (a, b) => font.MeasureString(mixed.Substring(a, b - a)).X * glyphScale).Sum();
                Require(Math.Abs(firstCaret - nativeOrigin - end) <= 1.5f / actualScale,
                    "chat caret agrees with independent native next-glyph ink, including trailing spaces: " + firstCaret + " vs " + (nativeOrigin + end));
                if (widest.Gap >= 1f)
                    Require(Math.Abs(isolated - end) > 3f, "the independent native ruler discriminates the prior isolated-character geometry");
                Console.WriteLine("CHAT DRAFT native measured ui=" + uiScale + " old-isolated=" + isolated + " next-glyph=" + end + " caret=" + (firstCaret - nativeOrigin));

                int between = mixed.IndexOf('界') + 1;
                float hit = Pen(mixed.Substring(0, between));
                var middle = new Vector2(nativeOrigin + hit, at.Y);
                Click(middle);
                Sample(middle, press: "插");
                Require(buffer.Text == mixed.Insert(between, "插"), "actual pointer places a queued character at the gap following the Chinese phrase");
                Replace("前e\u0301后X");
                Draw();
                chatLayout = Get(window, "chatDraftLayout");
                lines = (IList)Get(chatLayout, "Lines");
                size = Get(Get(lines[0], "Label"), "TextSize");
                nativeOrigin = originX - (float)Get(size, "OffsetX");
                var selected = new Vector2(nativeOrigin + Pen("前"), at.Y);
                Click(selected);
                Sample(selected, keys: new[] { Keys.LeftShift, Keys.Right });
                Require(buffer.SelectedText == "e\u0301", "physical Shift+Right selects the full combining text element");
                var before = Draw();
                Require(Enumerable.Range((int)(selected.X * actualScale), 15).Any(x => before[(int)((originY + 1) * actualScale) * (int)screen.X + x] == new Color(62, 101, 170)),
                    "the selected text element has a visible native selection rectangle");
                Sample(selected); Sample(selected, press: "中");
                Require(buffer.Text == "前中后X", "queued native input replaces the physically selected element exactly once");

                string wide = String.Concat(Enumerable.Repeat("W你", 128));
                Replace(wide);
                chatLayout = Get(window, "chatDraftLayout");
                lines = (IList)Get(chatLayout, "Lines");
                Require(lines.Count > 1, "large committed phrase wraps in the real chat composer");
                var last = lines[lines.Count - 1];
                string visual = (string)Get(Get(last, "Label"), "Text");
                size = Get(Get(last, "Label"), "TextSize");
                Draw();
                Require(buffer.Caret == wide.Length && Math.Abs(Anchor().X - (originX - (float)Get(size, "OffsetX") + Pen(visual))) <= 1.5f / actualScale,
                    "final wrapped row restarts the native first-bearing rule at the visible caret");
                float anchorY = Anchor().Y - 32;
                float scroll = (float)Get(window, "chatDraftOffset"), contentBottom = (float)Get(content, "Bottom");
                Require(scroll > 0 && anchorY > originY && anchorY <= contentBottom,
                    "auto-scrolling keeps the last wrapped row and IME caret inside the padded viewport: " + scroll + ", " + anchorY + " <= " + contentBottom);
                var stable = Get(window, "chatDraftLayout");
                Sample(at);
                Require(ReferenceEquals(stable, Get(window, "chatDraftLayout")), "an empty sample retains the actual measured draft lines");
                string fourLines = String.Join("\n", Enumerable.Repeat("系同一行", 4));
                buffer.SelectAll();
                Require(buffer.Insert(fourLines), "fixture places a known four-line draft");
                Prepare();
                buffer.MoveTo(0); buffer.Insert("首");
                buffer.MoveTo(buffer.Text.Length); buffer.Insert("末");
                Prepare();
                var changed = (IList)Get(Get(window, "chatDraftLayout"), "Lines");
                Require((string)Get(Get(changed[0], "Label"), "Text") == "首系同一行" &&
                    (string)Get(Get(changed[changed.Count - 1], "Label"), "Text") == "系同一行末",
                    "two edits before presentation refresh cannot share a stale prefix before the last edit");
                Replace("");
            }
            void Check(string label, object field)
            {
                var at = NativeToolsUiChecks.Point(field);
                Click(at);
                var buffer = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                Sample(at, press: "测");
                string committed = buffer.Text;
                var baseline = Draw();
                ime.Composition = "pin"; ime.Candidate = true;
                Sample(at);
                var composing = Draw(); var anchor = Anchor(); var crop = Crop(field);
                Require(!SameCrop(baseline, composing, crop), label + " shows inline composition in the actual surface");
                var point = Vector2.Transform(anchor - new Vector2(0, 32), Main.UIScaleMatrix);
                bool caretInk = Enumerable.Range(Math.Max(crop.Left, (int)point.X - 1), 3).Where(x => x < crop.Right).Any(x =>
                    composing[(int)(point.Y - 2) * (int)screen.X + x] == Color.White);
                int toggles = ime.Toggles, builds = (int)Get(window, "LayoutBuilds");
                Main.keyCount = 1; Main.keyInt[0] = '中'; Main.keyString[0] = "中";
                for (int frame = 0; frame < 3; frame++)
                {
                    Main.CurrentInputTextTakerOverride = null;
                    Call(physicalInput, "BeginUpdate");
                    var pixels = Draw();
                    Require(Anchor() == anchor && SameCrop(composing, pixels, crop) && Main.CurrentInputTextTakerOverride == null &&
                        Main.keyCount == 1 && Main.keyInt[0] == '中' && ReferenceEquals(buffer, Get(ai, "Editor")) && buffer.Text == committed,
                        label + " keeps anchor and field pixels through an empty native update and leaves the pending text untouched");
                }
                Require(crop.Contains((int)point.X, (int)point.Y - 1) && caretInk,
                    label + " publishes a visible caret baseline at the actual scaled field");
                var foreign = new object(); Main.CurrentInputTextTakerOverride = foreign; Draw();
                Require(nativeAnchor.GetValue(null) == null && ReferenceEquals(Main.CurrentInputTextTakerOverride, foreign), label + " cannot draw the candidate for a foreign owner");
                Main.CurrentInputTextTakerOverride = null;
                Draw(new Rectangle(0, 0, (int)screen.X, Math.Max(1, crop.Top - 1)));
                Require(nativeAnchor.GetValue(null) == null && ReferenceEquals(buffer, Get(ai, "Editor")), label + " suppresses a clipped anchor while retaining the edit");
                Require(ime.Toggles == toggles && (int)Get(window, "LayoutBuilds") == builds, label + " rendering never toggles IME or rebuilds layout");
                Draw();
                graphics.Image(Path.Combine(output, "companion-ime-" + label + ".png"), () => Call(window, "Draw"), Main.UIScaleMatrix, (int)screen.X, (int)screen.Y);
                ime.Composition = ""; ime.Candidate = false;
                Sample(at, keys: new[] { Keys.Enter }); Sample(at, keys: new[] { Keys.Enter }, press: "\r"); Sample(at);
                Require(ReferenceEquals(buffer, Get(ai, "Editor")) && buffer.Text == committed.Insert(buffer.Caret - 1, "中"),
                    label + " candidate confirmation commits once and the held Enter does not submit the editor");
                Console.WriteLine("PASS original XNA IME presentation: " + label + ", same 3 empty-frame crops and anchor, typed input resumed once.");
            }
            try
            {
                imeField.SetValue(text, ime.GetTransparentProxy());
                Main.screenWidth = (int)screen.X; Main.screenHeight = (int)screen.Y; Main.UIScale = 1.15f;
                PlayerInput.CacheOriginalScreenDimensions(); Prepare();
                CheckDraftGeometry(1f);
                CheckDraftGeometry(1.15f);
                Check("chat", Rect("chat-draft"));
                var chat = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                Sample(NativeToolsUiChecks.Point(Rect("chat-draft")), keys: new[] { Keys.LeftShift, Keys.Enter }, press: "\r");
                Require(chat.Text.Contains("\n"), "chat Shift+Enter still inserts a newline after the native IME candidate tail");
                Click(NativeToolsUiChecks.Point(Rect("model")));
                Check("model-field", Rect("model-field-base-setup"));
                Click(NativeToolsUiChecks.Point(Rect("model-provider")));
                Check("provider-search", Get(Get(window, "modelDropdownSearch"), "Rect"));
                Click(Vector2.Zero);
                Call(window, "LoadModelDraft", Call(window, "NewModelDraft")); Prepare();
                Click(NativeToolsUiChecks.Point(Rect("model-provider")));
                var popup = Get(window, "modelDropdownPanel");
                Click(new Vector2((float)Get(popup, "X") + 20, (float)Get(window, "ModelDropdownListTop") + 1.5f * (float)Get(window, "modelDropdownRow")));
                var draft = (LlmConnectionDraft)Get(window, "modelDraft");
                Require(draft.PresetId == "deepseek_official_chat", "the known real provider route opens a supported model discovery");
                draft.ApiKey = "isolated-test-key";
                var connections = Get(window, "modelConnections"); var oldTransport = Get(connections, "transport");
                var discovery = new DiscoveryTransport { Next = Task.FromResult<IReadOnlyList<LlmModelInfo>>(new[]
                { new LlmModelInfo("chat-one", "支持文字"), new LlmModelInfo("chat-two", "支持文字") }) };
                Set(connections, "transport", discovery);
                try
                {
                    Click(NativeToolsUiChecks.Point(Rect("model-discover")));
                    NativeQuickItemChecks.Until(() => { Prepare(); return Get(window, "modelPicker").ToString() == "Models"; });
                    Require(discovery.Reads == 1 && discovery.Inference == 0, "the actual discovered model page is available with a controlled connection reply");
                }
                finally { Set(connections, "transport", oldTransport); }
                Check("model-search", Rect("model-field-search"));
                Draw();
                var frozenCaret = Vector2.Transform(Anchor() - new Vector2(0, 32), Main.UIScaleMatrix);
                Main.UIScale = 1f; Draw();
                var reprojected = Vector2.Transform(Anchor() - new Vector2(0, 32), Main.UIScaleMatrix);
                Require(Vector2.Distance(frozenCaret, reprojected) < .01f,
                    "a scale transition projects the candidate to the same physical pixels as the prepared draw pass");
                Main.UIScale = 1.15f; Prepare();
                Set(physicalInput, "foregroundWindow", (Func<IntPtr>)(() => IntPtr.Zero));
                Call(physicalInput, "BeginUpdate"); Draw();
                Require(nativeAnchor.GetValue(null) == null && !(bool)Get(physicalInput, "CanPrepareText"), "real focus check closes the draw-only eligibility");
                Call(window, "Process", true, new KeyboardState(), Vector2.Zero, Main.UIScaleMatrix, screen, false, 0);
                Require(GetOptional(ai, "Editor") == null && !(bool)Get(text, "Owned"), "focus loss retires the actual editor lease");
                Console.WriteLine("PASS original XNA four AI edit consumers: 12 skipped-sample Draws, visible caret anchors, foreign/clipped/focus gates, scale reprojection, Chinese Enter and multiline tail.");
            }
            finally
            {
                Call(window, "Close"); imeField.SetValue(text, originalIme); Set(physicalInput, "foregroundWindow", foreground);
                Main.screenWidth = oldWidth; Main.screenHeight = oldHeight; Main.UIScale = scale; PlayerInput.CacheOriginalScreenDimensions();
                nativeAnchor.SetValue(null, null); Main.clrInput();
                NativeQuickItemChecks.Sample(physicalInput, Array.Empty<Keys>());
                NativeQuickItemChecks.Sample(physicalInput, Array.Empty<Keys>());
            }
        }

        private sealed class DiscoveryTransport : ILlmTransport
        {
            internal Task<IReadOnlyList<LlmModelInfo>> Next;
            internal int Reads, Inference;
            public Task<IReadOnlyList<LlmModelInfo>> DiscoverAsync(LlmConnectionSnapshot connection, CancellationToken cancellation)
            {
                Reads++;
                return Next;
            }
            public Task<LlmTurn> CompleteAsync(LlmConnectionSnapshot connection, LlmRequest request, Action<string> stream, CancellationToken cancellation)
            {
                Inference++;
                throw new InvalidOperationException("Model discovery did not request inference.");
            }
        }

        internal static void Run(object context)
        {
            Terraria.GameContent.Creative.CreativePowerManager.Initialize();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            var shell = Get(context, "Shell");
            var window = Get(shell, "CompanionUi");
            var state = Get(shell, "State");
            var layout = Get(state, "Layout");
            var renderer = Get(shell, "renderer");
            var physicalKeys = (HotkeyInput)Get(Get(window, "input"), "Hotkeys");
            var physical = new bool[HotkeyChord.KeyCount];
            var input = Get(Get(window, "aiInput"), "input");
            var imeField = input.GetType().GetField("ime", BindingFlags.Instance | BindingFlags.NonPublic);
            object originalIme = imeField.GetValue(input);
            var ime = new TextCandidate(imeField.FieldType);
            var screen = new Vector2(700, 500);
            Call(renderer, "RefreshResources");
            Call(renderer, "Prepare", state, screen.X, screen.Y, 1f);
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });

            object Control(string key) => ((IEnumerable)Get(window, "controls")).Cast<object>().SingleOrDefault(c =>
                ((string)Get(c, "Key")).StartsWith(key + "/", StringComparison.Ordinal));
            Vector2 At(string key) => NativeToolsUiChecks.Point(Get(Control(key) ?? throw new InvalidOperationException("Control absent: " + key), "Rect"));
            void Prepare() => Call(window, "PrepareLayout", Matrix.Identity, screen);
            void Sample(Vector2 point, bool left = false, Keys[] keys = null, string queue = "", int wheel = 0)
            {
                NativeToolsUiChecks.Mouse(point, left);
                Array.Clear(physical, 0, physical.Length);
                physical[256] = left;
                if (keys != null) foreach (Keys key in keys) physical[(int)key] = true;
                physicalKeys.Update(physical, true);
                Call(window, "BeforeInput", true);
                Main.keyCount = queue.Length;
                for (int i = 0; i < queue.Length; i++) { Main.keyInt[i] = queue[i]; Main.keyString[i] = queue[i].ToString(); }
                Call(window, "ProcessLayoutInput", true, new KeyboardState(keys ?? Array.Empty<Keys>()), point, Matrix.Identity, screen, true, wheel);
            }
            void Click(string key)
            {
                var point = At(key);
                Sample(point); Sample(point, true); Sample(point);
            }
            object[] Choices() => ((IEnumerable)Get(window, "modelDropdownChoices")).Cast<object>().ToArray();
            string[] ChoiceIds() => Choices().Select(choice => (string)Get(choice, "Id")).ToArray();
            Vector2 SearchPoint() => NativeToolsUiChecks.Point(Get(Get(window, "modelDropdownSearch"), "Rect"));
            Vector2 RowPoint(int index)
            {
                var popup = Get(window, "modelDropdownPanel");
                return new Vector2((float)Get(popup, "X") + 24, (float)Get(window, "ModelDropdownListTop") +
                    (index - (int)Get(window, "modelDropdownOffset") + .5f) * (float)Get(window, "modelDropdownRow"));
            }
            void PickOpen(string id)
            {
                int index = Array.IndexOf(ChoiceIds(), id);
                Require(index >= 0, "anchored dropdown choice is reachable: " + id);
                for (int i = 0; i < 25 && index >= (int)Get(window, "modelDropdownOffset") + (int)Get(window, "modelDropdownVisibleRows"); i++)
                    Sample(RowPoint((int)Get(window, "modelDropdownOffset")), wheel: -120);
                var point = RowPoint(index);
                Sample(point); Sample(point, true); Sample(point);
                Require(!(bool)Get(window, "ModelDropdownOpen"), "choosing one row closes its anchored dropdown");
            }
            void Pick(string key, string id) { Click(key); PickOpen(id); }
            Guid Create(string name)
            {
                Require((bool)Call(host, "Create", name), "real companion profile creation for chat UI");
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Call(archive, "IsSaved", id); });
                return id;
            }
            string Draft() => (string)Get(Get(Get(window, "currentChatDraft"), "Text"), "Text");
            void Trusted(Vector2 point, bool left = false, string queue = "", params Keys[] keys)
            {
                var inputState = Get(window, "input");
                Main.CurrentInputTextTakerOverride = null;
                NativeToolsUiChecks.Mouse(point, left);
                Call(inputState, "BeginUpdate");
                Call(window, "BeforeInput", true);
                PlayerInput.WritingText = false;
                Call(inputState, "AfterMapping");
                Main.keyState = new KeyboardState(keys);
                Call(inputState, "AfterKeyboardRefresh");
                Require((bool)Get(inputState, "CanUseInput"), "trusted text probe accepted the actual mapped input sample");
                Main.keyCount = queue.Length;
                for (int i = 0; i < queue.Length; i++) { Main.keyInt[i] = queue[i]; Main.keyString[i] = queue[i].ToString(); }
                Call(window, "ProcessLayoutInput", true, Main.keyState, point, Matrix.Identity, screen, true, 0);
            }
            void CheckFirstCandidate(ColdCandidateService service, Vector2 point, bool startsOnDown)
            {
                var ai = Get(window, "aiInput");
                Trusted(point); Trusted(point, true);
                if (!startsOnDown)
                {
                    Require(!service.IsEnabled && GetOptional(ai, "Editor") == null, "mouse-down before a release-owned field cannot enable IME");
                    Trusted(point);
                }
                var editor = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                string initial = editor.Text;
                Require(service.TypePinyin() && service.IsCandidateListVisible, "first candidate arrives at the field's accepted mouse edge without another sample");
                service.Confirm();
                Trusted(point, queue: "你");
                Require(editor.Text == initial.Insert(editor.Caret - 1, "你") && Main.keyCount == 0,
                    "the first event commits once in the activated editor");
                Call(ai, "End", true);
                Require(!service.IsEnabled, "retiring the field hands the native service back");
            }

            try
            {
                imeField.SetValue(input, ime.GetTransparentProxy());
                NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Call(window, "Toggle", Get(layout, "Viewport"));
                Prepare();
                Require(((IEnumerable)Get(host, "Profiles")).Cast<object>().Count() == 0, "the model page starts without any owned companion");
                Require(new[] { "inventory", "configuration-general", "configuration-action", "configuration-fishing", "chat", "model" }.All(key => Control(key) != null), "all top-level controls are real hit targets");
                Click("model");
                Require(GetOptional(window, "modelDraft") != null &&
                    new[] { "model-provider", "model-field-base-setup", "model-field-api-key", "model-field-model-id", "model-test-chat", "model-save-use" }
                        .All(key => Control(key) != null && (bool)Get(Control(key), "Enabled")) &&
                    new[] { "model-create", "model-copy", "model-delete", "model-field-name", "model-enabled", "model-default", "model-plan", "model-region", "model-test-tools" }
                        .All(key => Control(key) == null) && !(bool)Get(Control("model-save-use"), "Selected"),
                    "the zero-profile narrow page immediately exposes a complete custom connection form");
                var connections = Get(host, "ChatConnections");
                CheckModelResultSubject(window, connections);
                WithNativeEditingService(window, service =>
                {
                    CheckFirstCandidate(service, At("model-field-base-setup"), false);
                    Click("model-provider");
                    CheckFirstCandidate(service, SearchPoint(), true);
                    Call(window, "CloseModelDropdown");
                });
                Click("model-provider");
                Require(ChoiceIds()[0] == "provider-custom", "the first real provider row is Custom");
                int oldScroll = Convert.ToInt32(Get(window, "modelOffset"));
                var firstPopupRow = RowPoint(0);
                Sample(firstPopupRow, true);
                Sample(firstPopupRow, true, wheel: -120);
                Sample(firstPopupRow);
                Require((bool)Get(window, "ModelDropdownOpen") && (int)Get(window, "modelDropdownOffset") > 0 &&
                    Convert.ToInt32(Get(window, "modelOffset")) == oldScroll, "scrolling changes popup choices, cancels old presses, and leaves the form fixed");
                Click("chat");
                Require((int)Get(window, "page") == 3 && !(bool)Get(window, "ModelDropdownOpen"),
                    "clicking outside consumes the opening press and release before the tab below receives input");
                Click("model-provider");
                Sample(Vector2.Zero, keys: new[] { Keys.Escape });
                Sample(Vector2.Zero, keys: new[] { Keys.Escape });
                Require((bool)Get(window, "Visible") && !(bool)Get(window, "ModelDropdownOpen") && physicalKeys.IsSuppressed((int)Keys.Escape),
                    "Escape closes only the dropdown and owns the held native cancellation tail");
                Sample(Vector2.Zero);
                Click("model-provider");
                var armed = RowPoint(1);
                Sample(armed, true);
                Call(window, "Invalidate"); Prepare();
                Sample(armed);
                Require((bool)Get(window, "ModelDropdownOpen") && ((LlmConnectionDraft)Get(window, "modelDraft")).PresetId == "custom_openai_chat",
                    "a layout rebuild between press and release cannot pick the old row");
                Sample(Vector2.Zero, true); Sample(Vector2.Zero);
                Click("chat");
                Click("chat-open-model");
                Require(Control("model-field-model-id") != null && !(bool)Get(window, "ModelDropdownOpen"),
                    "go to model settings from chat resets an earlier selection subpage to the first-use form");
                Click("model-provider");
                var search = SearchPoint();
                Sample(search, true); Sample(search);
                Sample(search, queue: "Claude");
                Sample(search, keys: new[] { Keys.Enter }, queue: "\r");
                Sample(search);
                Require(ChoiceIds().Contains("provider-anthropic") && !ChoiceIds().Contains("provider-deepseek"),
                    "provider filtering accepts an official alias and excludes unrelated profiles");
                int builds = (int)Get(window, "LayoutBuilds");
                var choices = Get(window, "modelDropdownChoices");
                for (int frame = 0; frame < 120; frame++) Prepare();
                Require((int)Get(window, "LayoutBuilds") == builds && ReferenceEquals(choices, Get(window, "modelDropdownChoices")),
                    "stable model path reuses filtered options and layout for 120 prepares");
                Sample(Vector2.Zero, true); Sample(Vector2.Zero);
                var modelPoint = NativeToolsUiChecks.Point(Get(window, "modelScrollView"));
                void ScrollTo(string key)
                {
                    for (int i = 0; i < 32 && Control(key) == null; i++) Sample(modelPoint, wheel: -120);
                    Require(Control(key) != null, "scroll reveals " + key);
                }
                void ToTop() { Set(window, "modelOffset", 0); Call(window, "Invalidate"); Prepare(); }
                ScrollTo("model-manage"); Click("model-manage"); Click("model-save-name");
                NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelWrite") == null; });
                string[] Feedback() => ((IEnumerable)Get(window, "labels")).Cast<object>().Select(label => (string)Get(label, "Text")).ToArray();
                Require(Feedback().Contains("保存未完成") && Feedback().Contains("请填写或选择模型 ID。") && Control("model-test-details") != null,
                    "a real failed configuration write exposes its actionable cause on the management page");
                Click("model-test-details");
                Require(!Feedback().Contains("请填写或选择模型 ID。"), "management can collapse its visible failure details");
                Click("model-back-to-setup");
                void SetPreset(LlmPreset preset)
                {
                    ToTop();
                    Pick("model-provider", "provider-" + preset.Provider);
                    var active = (LlmPreset)Get(window, "modelPreset");
                    if (active.PlanId != preset.PlanId) Pick("model-plan", "plan-" + preset.PlanId);
                    active = (LlmPreset)Get(window, "modelPreset");
                    if (active.Region != preset.Region) Pick("model-region", "region-" + preset.Region);
                    active = (LlmPreset)Get(window, "modelPreset");
                    if (active.Id != preset.Id && preset.Provider != "custom" && !(bool)Get(window, "modelAdvancedExpanded"))
                    { ScrollTo("model-advanced"); Click("model-advanced"); }
                    if (active.Protocol != preset.Protocol)
                    { ScrollTo("model-protocol"); Pick("model-protocol", "protocol-" + preset.Protocol); }
                    active = (LlmPreset)Get(window, "modelPreset");
                    if (active.Id != preset.Id)
                    { ScrollTo("model-template"); Pick("model-template", "template-" + preset.Id); }
                    var draft = (LlmConnectionDraft)Get(window, "modelDraft");
                    Require(draft.PresetId == preset.Id && draft.Protocol == preset.Protocol && draft.BaseUrl == (preset.BaseUrl ?? "") &&
                        draft.InferencePath == (preset.InferencePath ?? ""), "UI applies the full request route: " + preset.Id + " (actual " + draft.PresetId + ")");
                }
                var presets = ((IEnumerable)Get(connections, "Presets")).Cast<LlmPreset>().ToDictionary(preset => preset.Id);
                string[] previouslyHidden =
                {
                    "custom_openai_chat", "custom_openai_responses", "custom_anthropic_messages",
                    "minimax_china_chat", "minimax_international_chat", "minimax_china_subscription_chat", "minimax_international_subscription_chat",
                    "openai_official_chat", "xai_official_chat", "openrouter_official_responses", "mimo_account_region_chat",
                    "bailian_cn_beijing_token_responses", "bailian_ap_southeast_1_token_responses",
                    "ark_beijing_coding_plan_responses", "ark_beijing_agent_plan_responses", "bailian_workspace_beijing_chat"
                };
                foreach (string id in previouslyHidden) SetPreset(presets[id]);
                SetPreset(presets.Values.First(item => item.Policy == "reference_only"));
                ToTop();
                Require(((IEnumerable)Get(window, "labels")).Cast<object>().Any(label => (string)Get(label, "Text") == "Base URL") &&
                    new[] { "model-test-chat", "model-test-tools", "model-save-use", "model-discover" }.All(key => Control(key) == null),
                    "the reference plan shows its address without any network or save action");
                SetPreset(presets["custom_openai_chat"]);
                ToTop();
                Click("model-field-base-setup");
                const string customBase = "https://example.invalid/custom/v1";
                var baseField = At("model-field-base-setup");
                Sample(baseField, queue: customBase);
                Sample(baseField, keys: new[] { Keys.Enter }, queue: "\r");
                Sample(baseField);
                ScrollTo("model-advanced");
                if ((bool)Get(window, "modelAdvancedExpanded")) Click("model-advanced");
                ToTop(); ScrollTo("model-advanced");
                Click("model-advanced");
                Require(Control("model-test-chat") != null && Control("model-save-use") != null && (bool)Get(window, "modelAdvancedExpanded"),
                    "advanced fields expand in place while the fixed basic actions remain available");
                ScrollTo("model-test-tools");
                Require((bool)Get(Control("model-test-tools"), "Enabled"), "advanced conversation settings expose the real safe tool test");
                Require(((LlmConnectionDraft)Get(window, "modelDraft")).BaseUrl == customBase, "opening or closing disclosure preserves the entered custom address");
                Sample(modelPoint, wheel: -120);
                int scroll = Convert.ToInt32(Get(window, "modelOffset"));
                Require(scroll > 0, "model rows have a real independent scroll range");
                Click("chat"); Click("model");
                Require(Convert.ToInt32(Get(window, "modelOffset")) == scroll, "view changes preserve model scroll");
                ToTop();
                ScrollTo("model-field-api-key");
                Click("model-field-api-key");
                var secretPoint = At("model-field-api-key");
                const string testSecret = "fixture-only-test-key";
                Sample(secretPoint, queue: testSecret);
                var aiInput = Get(window, "aiInput");
                Require((bool)Get(aiInput, "Secret") && !((string)Get(Get(window, "modelEditView"), "Text")).Contains(testSecret),
                    "the key field has a separate masked presentation");
                Sample(secretPoint, keys: new[] { Keys.Enter }, queue: "\r");
                ScrollTo("model-api-key-reveal");
                Click("model-api-key-reveal");
                Require((string)Get(window, "modelRevealedValue") == testSecret, "explicit reveal reads the current draft key");
                Click("chat");
                Require(GetOptional(window, "modelRevealedValue") == null, "page switch retires the revealed secret projection");
                Click("model");
                ToTop();
                Pick("model-provider", "provider-glm");
                ScrollTo("model-apply-preset"); Click("model-apply-preset");
                ScrollTo("model-credential");
                Click("model-credential");
                Require(ChoiceIds().Contains("credential-standard_api_key") && ChoiceIds().Contains("credential-legacy_compatible_key"),
                    "the actual GLM standard preset presents both supported credential categories");
                PickOpen("credential-legacy_compatible_key");
                var glm = Get(window, "modelDraft");
                Require((string)Get(glm, "CredentialKind") == "legacy_compatible_key" && GetOptional(glm, "ApiKey") == null,
                    "selecting the explicit credential category keeps the old provider's key out of this draft");

                ToTop();
                Pick("model-provider", "provider-ollama");
                var liveTransport = Get(connections, "transport");
                var discovery = new DiscoveryTransport();
                Set(connections, "transport", discovery);
                try
                {
                    void PollDiscovery() => NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelRead") == null; });
                    string ModelId() => ((LlmConnectionDraft)Get(window, "modelDraft")).Model;
                    void Read(params LlmModelInfo[] models)
                    {
                        discovery.Next = Task.FromResult<IReadOnlyList<LlmModelInfo>>(models);
                        Click("model-discover"); PollDiscovery();
                    }
                    Read(new LlmModelInfo("text-one", "支持文字"), new LlmModelInfo("text-two", "支持文字"));
                    Require(Control("model-found-text-one") != null && Control("model-found-text-two") != null && ModelId() == "",
                        "getting multiple live models fills and opens the picker without choosing one");
                    WithNativeEditingService(window, service => CheckFirstCandidate(service, At("model-field-search"), false));
                    Click("model-found-text-two");
                    Require(ModelId() == "text-two" && Control("model-view-models") != null, "selecting a model returns to the configuration and keeps the fetched list");
                    Click("model-view-models");
                    Require(Control("model-found-text-one") != null && Control("model-found-text-two") != null && discovery.Reads == 1,
                        "reopening a fetched list does not make another discovery request");
                    Click("model-return");
                    Read(new LlmModelInfo("only-text", "支持文字"));
                    Require(ModelId() == "text-two" && Control("model-found-only-text") != null, "a populated draft keeps its model when discovery returns one other model");
                    Click("model-return");
                    Read();
                    Require(ModelId() == "text-two" && Control("model-found-only-text") == null && Control("model-field-model-id") != null,
                        "an empty list keeps the entered model and stays on the form");
                    discovery.Next = Task.FromException<IReadOnlyList<LlmModelInfo>>(new LlmException(LlmFailure.DiscoveryUnavailable, "fixture failure"));
                    Click("model-discover"); PollDiscovery();
                    Require(ModelId() == "text-two" && Control("model-field-model-id") != null, "a failed lookup leaves the typed model and form available");
                    var late = new TaskCompletionSource<IReadOnlyList<LlmModelInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
                    discovery.Next = late.Task;
                    Click("model-discover");
                    Pick("model-provider", "provider-custom");
                    late.SetResult(new[] { new LlmModelInfo("wrong-provider", "支持文字") });
                    PollDiscovery();
                    Require(Control("model-field-base-setup") != null && GetOptional(window, "discoveredModels") == null,
                        "changing connection identity prevents a late model list from reopening the picker");
                    Pick("model-provider", "provider-ollama");
                    Read(new LlmModelInfo("fixture-local-model", "支持文字"));
                    Require(ModelId() == "fixture-local-model" && Control("model-found-fixture-local-model") != null && discovery.Inference == 0,
                        "a single known text model fills an empty draft and opens its list without an inference request");
                    Click("model-return");
                }
                finally { Set(connections, "transport", liveTransport); }
                Click("model-save-use");
                NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelWrite") == null; });
                var used = Get(window, "modelDraft");
                var oldDefault = (Guid)Get(used, "Id");
                Require((bool)Get(connections, "Enabled") && (Guid)Get(connections, "DefaultId") == oldDefault &&
                    ((string)Get(used, "DisplayName")).Contains("fixture-local-model"),
                    "the normal first-use button saves, names and activates a local connection as default without a companion");

                Guid first = Create("聊天队友甲"), second = Create("聊天队友乙");
                Prepare(); Click("profile:" + first);
                ScrollTo("model-manage");
                Click("model-manage");
                ScrollTo("model-bind"); Click("model-bind");
                NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelWrite") == null; });
                ToTop(); Click("model-create");
                Click("model-provider");
                Require(ChoiceIds()[0] == "provider-custom" && ((LlmConnectionDraft)Get(window, "modelDraft")).PresetId == "custom_openai_chat",
                    "the actual management New connection action starts with a blank custom configuration and Custom as the first option");
                PickOpen("provider-custom");
                Pick("model-protocol", "protocol-openai_responses");
                Click("model-field-base-setup");
                Sample(At("model-field-base-setup"), queue: "http://127.0.0.1:11434/v1");
                Click("model-field-model-id");
                Sample(At("model-field-model-id"), queue: "next-default-model");
                Click("model-save-use");
                NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelWrite") == null; });
                var newDefault = (LlmConnectionDraft)Get(window, "modelDraft");
                var owner = (Guid)Get(Call(window, "CurrentProfile"), "OwnerId");
                Require((Guid)Get(connections, "DefaultId") == newDefault.Id && newDefault.Id != oldDefault &&
                    (Guid)Call(connections, "GetBinding", owner, first) == oldDefault && Call(connections, "GetBinding", owner, second) == null,
                    "saving a custom Responses draft changes the default independently of explicit teammate overrides");
                Click("chat");
                NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); Prepare();
                    return ((string)Get(Get(window, "chatView"), "Connection")).Contains("fixture-local-model"); });
                Click("profile:" + second);
                NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); Prepare();
                    var view = Get(window, "chatView");
                    return ((string)Get(view, "Connection")).Contains("next-default-model") && (bool)Get(view, "CanSend"); });
                WithNativeEditingService(window, service =>
                {
                    var ai = Get(window, "aiInput");
                    var text = Get(ai, "input");
                    CheckFirstCandidate(service, At("chat-draft"), false);
                    Trusted(At("chat-draft")); Trusted(At("chat-draft"), true); Trusted(At("chat-draft"));
                    var editor = (JueMingR.Features.Text.TextEditBuffer)Get(ai, "Editor");
                    editor.SelectAll(); editor.DeleteSelection();
                    var remote = new NativeCompanionChatChecks.Transport
                    {
                        Reply = request => Task.FromResult(new LlmTurn("收到。", Array.Empty<LlmToolCall>(),
                            "{\"role\":\"assistant\",\"content\":\"收到。\"}"))
                    };
                    var priorTransport = Get(host, "chatTransport");
                    Set(host, "chatTransport", remote);
                    void MouseSend()
                    {
                        Require((bool)Get(Control("chat-send"), "Enabled"), "the clicked production Send button is available");
                        var point = At("chat-send");
                        Trusted(point); Trusted(point, true); Trusted(point);
                    }
                    void StillEditing(string expected)
                    {
                        Require(ReferenceEquals(editor, GetOptional(ai, "Editor")) && editor.Text == expected && PlayerInput.WritingText &&
                            service.TypePinyin() && service.IsCandidateListVisible, "mouse send returns directly to the existing editor and accepts a new event");
                        service.Confirm();
                    }
                    try
                    {
                        MouseSend();
                        StillEditing("");
                        Trusted(At("chat-draft"), queue: "问");
                        Require(service.TypePinyin(), "active editor accepts a composition before send");
                        service.FinalOnDisable = "尾";
                        Set(host, "chatStopping", 1);
                        MouseSend();
                        Set(host, "chatStopping", 0);
                        StillEditing("问尾");
                        Require(Main.keyCount == 0, "synchronous completion is drained before the request and cannot leak to the next sample");
                        MouseSend();
                        StillEditing("");
                        NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); Prepare(); return !(bool)Get(Get(window, "chatView"), "IsRunning"); });
                        Require(((IEnumerable<LlmHistoryEntry>)Get(Get(window, "chatView"), "Entries")).Count(entry =>
                            entry.Kind == "user" && entry.Text == "问尾") == 1, "successful mouse send transmits the final text exactly once");
                        Trusted(At("chat-draft"), queue: "键");
                        Trusted(At("chat-draft"), queue: "\r", keys: new[] { Keys.Enter });
                        StillEditing("");
                        Func<bool> close = () => { Call(ai, "End", true); return false; };
                        Call(text, "Submit", close, false);
                        Require(GetOptional(ai, "Editor") == null && !service.TypePinyin() && Main.CurrentInputTextTakerOverride == null,
                            "a synchronous retirement inside submission never re-enables the old editor");
                        NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); Prepare(); return !(bool)Get(Get(window, "chatView"), "IsRunning"); });
                    }
                    finally { Set(host, "chatStopping", 0); Set(host, "chatTransport", priorTransport); }
                });
                Console.WriteLine("PASS native HandleIME lifecycle: four accepted field edges, empty/rejected/accepted mouse sends, keyboard send, single final text and synchronous editor retirement.");
                Click("model"); ScrollTo("model-manage"); Click("model-manage");
                Click("model-enabled");
                NativeQuickItemChecks.Until(() => { Prepare(); return GetOptional(window, "modelWrite") == null; });
                Require(!(bool)Get(connections, "Enabled"), "explicit connection management can turn the feature off before the offline chat checks");
                Click("model-back-to-setup");

                Prepare(); Click("profile:" + first); Click("chat"); Click("chat-draft");
                var editAt = At("chat-draft");
                Sample(editAt, queue: "你好");
                Require((bool)Get(window, "OwnsTextToken") && Main.blockInput && Draft() == "你好", "chat editor acquires the real native lease and commits UTF-16 characters");
                ime.Composition = "shi"; ime.Candidate = true;
                Sample(editAt, keys: new[] { Keys.LeftShift, Keys.Enter }, queue: "\r");
                ime.Composition = ""; ime.Candidate = false;
                Sample(editAt, keys: new[] { Keys.LeftShift, Keys.Enter }, queue: "世\r");
                Sample(editAt, keys: new[] { Keys.LeftShift, Keys.Enter }, queue: "\r");
                Require(Draft() == "你好世", "IME confirmation and its held Enter tail leave the committed candidate intact without inserting a line");
                Sample(editAt);
                Sample(editAt, keys: new[] { Keys.LeftShift, Keys.Enter }, queue: "\r");
                Sample(editAt, keys: new[] { Keys.LeftShift, Keys.Enter }, queue: "\r");
                Require(Draft() == "你好世\n", "Shift+Enter inserts exactly one newline per physical press");
                Sample(editAt);
                Sample(editAt, keys: new[] { Keys.Enter }, queue: "\r");
                Require(Draft() == "你好世\n", "a disabled connection never clears the draft on Enter");
                Click("profile:" + second);
                Require(Draft() == "" && GetOptional(window, "Editor") == null && !Main.blockInput,
                    "another target opens its own draft and the previous edit releases the native lease");
                Click("profile:" + first);
                Require(Draft() == "你好世\n", "the draft returns to its original target on selection");
                CheckHistoryMeasurement(window, layout);
                CheckHistoryPresentation(window);
                CheckImePixelBoundary(window);
                Click("chat-draft"); Sample(editAt);
                Click("model"); Sample(Vector2.Zero);
                Require(GetOptional(window, "Editor") == null && !Main.blockInput && Main.CurrentInputTextTakerOverride == null && !PlayerInput.WritingText,
                    "page switch releases the trusted native text consumer");
                Console.WriteLine("PASS companion four-page input, zero-profile model settings, provider aliases, per-page scroll, IME Enter priority, held Shift+Enter and target drafts.");
            }
            finally
            {
                Call(window, "Close");
                imeField.SetValue(input, originalIme);
                NativeToolsUiChecks.Mouse(Vector2.Zero, false);
                Main.clrInput();
            }
        }

        private static void CheckHistoryPresentation(object window)
        {
            var now = DateTimeOffset.UtcNow;
            Guid first = Guid.NewGuid(), second = Guid.NewGuid();
            LlmHistoryEntry New(string kind, string text, LlmHistoryPresentation presentation = LlmHistoryPresentation.Direct, Guid? process = null) =>
                new LlmHistoryEntry(Guid.NewGuid(), kind, text, now, presentation, process);
            var old = New("unknown", "旧记录\ud800\u001b正常尾部");
            var query = New("query", "纯问答留在正文");
            var firstStep = New("query", "后台检查水池", LlmHistoryPresentation.Process, first);
            var otherStep = New("action", "另一个同名委托已受理", LlmHistoryPresentation.Process, second);
            var nextStep = New("status", "原委托暂停后继续", LlmHistoryPresentation.Process, first);
            var result = New("action", "原委托部分完成，缺少鱼饵", LlmHistoryPresentation.Result, first);
            var entries = new[] { New("user", "提问"), old, query, firstStep, otherStep, nextStep, result, New("assistant", "最终回复") };
            object[] Visible() => ((IEnumerable)Get(window, "chatBlocks")).Cast<object>().ToArray();
            Guid[] IDs() => Visible().Select(block => GetOptional(block, "Entry") as LlmHistoryEntry).Where(entry => entry != null).Select(entry => entry.Id).ToArray();
            Call(window, "UpdateChatHistory", (object)entries);
            Require(IDs().SequenceEqual(entries.Where(entry => entry.Presentation != LlmHistoryPresentation.Process).Select(entry => entry.Id)) &&
                Visible().Count(block => GetOptional(block, "Toggle") != null) == 2, "only explicit process metadata collapses; old/queries/replies/late results remain visible");
            var legacy = Visible().Single(block => ReferenceEquals(GetOptional(block, "Entry"), old));
            Require((string)Get(Get(legacy, "Lines"), "Text") == "旧记录��正常尾部" && old.Text == "旧记录\ud800\u001b正常尾部",
                "legacy malformed UTF-16 and controls are replaced only in the projection");
            Call(window, "ToggleChatProcess", first);
            Require(IDs().Contains(firstStep.Id) && IDs().Contains(nextStep.Id) && IDs().Contains(result.Id) && !IDs().Contains(otherStep.Id),
                "expanding the original process reveals each phase without opening another process or removing the result");
            Call(window, "ToggleChatProcess", first);
            Require(!IDs().Contains(firstStep.Id) && IDs().Contains(result.Id) && ReferenceEquals(Get(window, "chatEntries"), entries),
                "closing the process leaves the original history used for copy intact");
        }

        private static void CheckImePixelBoundary(object window)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var assembly = window.GetType().Assembly;
            var rect = assembly.GetType("JueMingR.TerrariaHost.F5.F5Rect", true);
            object Area(float x, float y, float width, float height) => Activator.CreateInstance(rect,
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { x, y, width, height }, null);
            var method = assembly.GetType("JueMingR.TerrariaHost.F5.F5ControlRenderer", true).GetMethod("ProjectImeCaret", flags);
            foreach (var top in new[] { 602, 603 })
            {
                Matrix scale = Matrix.CreateScale(1.2f);
                var field = Area(16, 502.25f, 220, 40);
                var caret = Area(40, 502.25f, 1, 19);
                var args = new[] { field, caret, new Rectangle(0, top, 500, 100), scale, scale, (object)true, null, null };
                if (top == 602) args[0] = args[1] = Area(40, 501.5f, 50, 19);
                Require((bool)method.Invoke(null, args), "fractional scissor must keep the partly visible native caret at pixel " + top);
                var visible = args[6];
                var anchor = (Vector2)args[7];
                float start = (float)Get(visible, "Y") * 1.2f;
                Require(Math.Abs(start - top) < .001f && anchor.Y > start / 1.2f + 32f, "caret clip and anchor agree in physical pixels at " + top);
                args[2] = new Rectangle(0, 550, 500, 10);
                Require(!(bool)method.Invoke(null, args), "fully occluded native caret does not publish an anchor");
            }
            Console.WriteLine("PASS 120% physical caret across 602/603 and partial versus complete occlusion.");
        }

        private static void CheckModelResultSubject(object window, object connections)
        {
            var presets = ((IEnumerable)Get(connections, "Presets")).Cast<LlmPreset>().ToArray();
            string model = "fixture-model";
            var meter = presets.Single(preset => preset.Id == "minimax_china_anthropic");
            var subscription = presets.Single(preset => preset.Id == "minimax_china_subscription_anthropic");
            var draft = new LlmConnectionDraft(Guid.NewGuid()) { DisplayName = "测试连接", BaseUrl = meter.BaseUrl, Model = model };
            string regular = (string)Call(window, "ModelTestSubject", draft, meter);
            string plan = (string)Call(window, "ModelTestSubject", draft, subscription);
            Require(meter.BaseUrl == subscription.BaseUrl && regular.Contains(meter.PlanLabel) && plan.Contains(subscription.PlanLabel) &&
                regular.Contains(meter.RegionLabel) && plan.Contains(subscription.RegionLabel) && regular != plan &&
                regular.Contains("api.minimax.cn / " + model) && plan.Contains("api.minimax.cn / " + model),
                "connection tests identify plan, region, final host and selected model even where different plans share one host");
        }

        private static void CheckHistoryMeasurement(object window, object layout)
        {
            var now = DateTimeOffset.UtcNow;
            var entries = Enumerable.Range(0, 100).Select(i => new LlmHistoryEntry(Guid.NewGuid(),
                i == 2 ? "action" : "assistant", i == 2 ? "正在钓鱼。" : "队友回复 " + i, now)).ToArray();
            object[] Blocks() => ((IEnumerable)Get(window, "chatBlocks")).Cast<object>().ToArray();
            int Measurements() => (int)Get(layout, "MeasurementCount");
            void Update(LlmHistoryEntry[] records) => Call(window, "UpdateChatHistory", (object)records);
            Update(entries);
            var old = Blocks();
            Set(window, "followChat", false);
            Set(window, "chatOffset", (float)Get(old[12], "Top") + 8f);
            int before = Measurements();
            entries = entries.Skip(1).Concat(new[] { new LlmHistoryEntry(Guid.NewGuid(), "user", "该结束了。", now) }).ToArray();
            Update(entries);
            var afterTrim = Blocks();
            Require(Measurements() - before < 20 && ReferenceEquals(Get(old[12], "Lines"), Get(afterTrim[11], "Lines")),
                "a full history evicts its first entry and only measures the new row");
            Require((float)Get(window, "chatOffset") == (float)Get(afterTrim[11], "Top") + 8f,
                "trimming the oldest row keeps the same visible conversation anchor");
            var changed = entries[1];
            var revised = (LlmHistoryEntry[])entries.Clone();
            revised[1] = new LlmHistoryEntry(changed.Id, changed.Kind, "已停止钓鱼。\n队友开始跟随。", now.AddSeconds(1));
            var originalLines = Get(afterTrim[1], "Lines");
            before = Measurements();
            Update(revised);
            var afterAction = Blocks();
            Require(Measurements() - before < 28 && !ReferenceEquals(Get(afterAction[1], "Lines"), originalLines) &&
                ReferenceEquals(Get(afterTrim[11], "Lines"), Get(afterAction[11], "Lines")),
                "an early activity receipt updates its row without measuring the trailing history again");
            Require((float)Get(window, "chatOffset") == (float)Get(afterAction[11], "Top") + 8f,
                "an action card changing height keeps older reading in the same place");
        }
    }
}
