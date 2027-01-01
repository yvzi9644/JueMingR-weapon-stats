using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using JueMingR.Features.Llm;
using JueMingR.Infrastructure.Llm;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Llm;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionOrdinaryColdChecks
    {
        private const string ProfileName = "单一版隔离队友";
        private const string OtherName = "另一个隔离队友";
        private const string OldOrder = "去钓鱼并一直跟随。";
        private static int transportCalls, modelReads;

        internal static void Run(string content, string output)
        {
            // Leave room for both GUIDs and the atomic archive suffix
            // under the ordinary .NET Framework path limit.
            string isolated = Path.Combine(Path.GetFullPath(output), Path.GetRandomFileName());
            RunProcess(content, isolated, "CompanionOrdinaryColdSeed");
            RunProcess(content, isolated, "CompanionOrdinaryColdVerify");
        }

        private static void RunProcess(string content, string isolated, string scope)
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                Quote(Program.Repository) + " " + Quote(Path.GetFullPath(content)) + " " + Quote(isolated) + " " + scope)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            NativeScopeDispatch.PrepareOwnedChild(start);
            using (var child = Process.Start(start))
            {
                var stdout = child.StandardOutput.ReadToEndAsync();
                var stderr = child.StandardError.ReadToEndAsync();
                // Each cold process includes native composition and real archive
                // I/O. This bound detects a hung fixture, not a gameplay latency limit.
                const int timeoutMs = 120000;
                if (!child.WaitForExit(timeoutMs))
                {
                    child.Kill();
                    child.WaitForExit();
                    Console.Write(stdout.GetAwaiter().GetResult());
                    Console.Error.Write(stderr.GetAwaiter().GetResult());
                    throw new TimeoutException(scope + " timed out after " + timeoutMs + " ms.");
                }
                Console.Write(stdout.GetAwaiter().GetResult());
                Console.Error.Write(stderr.GetAwaiter().GetResult());
                Require(child.ExitCode == 0, scope + " failed with exit code " + child.ExitCode);
            }
        }

        private static string Quote(string path) => "\"" + path.TrimEnd('\\') + "\"";

        internal static void RunChild(bool seed)
        {
            string candidate = Path.Combine(Program.Repository,
                "artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll");
            string version = FileVersionInfo.GetVersionInfo(candidate).ProductVersion;
            string expectedVersion = XDocument.Load(Path.Combine(Program.Repository, "Directory.Build.props")).Root
                .Elements("PropertyGroup").SelectMany(group => group.Elements("Version")).Single().Value;
            var identity = System.Text.RegularExpressions.Regex.Match(version ?? "",
                "^" + System.Text.RegularExpressions.Regex.Escape(expectedVersion) + @"\+([a-f0-9]{40})$");
            Require(identity.Success, "current ordinary Host reports assigned version " + expectedVersion + " and a full source identity: " + version);
            string package = "continuous-processing-" + identity.Groups[1].Value;
            string root = Path.Combine(Terraria.Program.SavePath, "composition");
            string history = Path.Combine(root, "JueMingRData", "Llm");
            var before = seed ? null : Snapshot(history);
            Require(seed || before.Count >= 7, "the fresh process has public settings, credentials, histories and their recovery files");
            if (seed)
            {
                NativeQuickItemChecks.Run(context => Seed(context, root), processing: true, shortFeedback: true, candidatePackageId: package);
                return;
            }

            var sentinel = new Harmony("JueMingR.Tests.OrdinaryCold");
            transportCalls = modelReads = 0;
            Patch(sentinel, typeof(LlmHttpTransport), nameof(LlmHttpTransport.CompleteAsync), nameof(RejectInference));
            Patch(sentinel, typeof(LlmHttpTransport), nameof(LlmHttpTransport.DiscoverAsync), nameof(RejectDiscovery));
            Patch(sentinel, typeof(LlmFileStore), nameof(LlmFileStore.LoadAsync), nameof(CountModelRead));
            Patch(sentinel, typeof(LlmFileStore), nameof(LlmFileStore.LoadChatArchiveAsync), nameof(CountModelRead));
            try
            {
                NativeQuickItemChecks.Run(context => Verify(context, root, history, before, sentinel),
                    processing: true, shortFeedback: true, candidatePackageId: package);
                Require(Volatile.Read(ref transportCalls) == 0, "ordinary process exit sends no model requests");
            }
            finally { sentinel.UnpatchAll(sentinel.Id); }
        }

        private static void Patch(Harmony harmony, Type kind, string method, string prefix) =>
            harmony.Patch(AccessTools.Method(kind, method), prefix: new HarmonyMethod(AccessTools.Method(typeof(NativeCompanionOrdinaryColdChecks), prefix)));

        private static void CountModelRead() => Interlocked.Increment(ref modelReads);

        private static bool RejectInference(ref Task<LlmTurn> __result)
        {
            Interlocked.Increment(ref transportCalls);
            __result = Task.FromException<LlmTurn>(new InvalidOperationException("The ordinary product requested model inference."));
            return false;
        }

        private static bool RejectDiscovery(ref Task<IReadOnlyList<LlmModelInfo>> __result)
        {
            Interlocked.Increment(ref transportCalls);
            __result = Task.FromException<IReadOnlyList<LlmModelInfo>>(new InvalidOperationException("The ordinary product requested model discovery."));
            return false;
        }

        private static Dictionary<string, string> Snapshot(string directory)
        {
            using (var hash = SHA256.Create())
                return Directory.GetFiles(directory, "*", SearchOption.AllDirectories).ToDictionary(
                    path => path.Substring(directory.Length + 1), path => BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))), StringComparer.Ordinal);
        }

        private static void Update(object context)
        {
            NativeQuickItemChecks.BeginWorldStep();
            Call(context, "UpdateRuntime");
        }

        private static CompanionProfile Profile(object host, string name) =>
            ((IEnumerable<CompanionProfile>)Get(host, "Profiles")).Single(profile => profile.Name == name);

        private static void Seed(object context, string root)
        {
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Update(context); return (bool)Get(archive, "Ready"); });
            foreach (string name in new[] { ProfileName, OtherName })
            {
                Require((bool)Call(host, "Create", name), "ordinary runtime creates an isolated profile: " + Get(host, "Feedback"));
                var id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Update(context); return (bool)Call(archive, "IsSaved", id); });
            }

            // Write old documents through the isolated storage fixture without
            // initializing a model connection, purchasing anything or sending.
            using (var store = new LlmFileStore(root))
            {
                var config = store.LoadAsync().GetAwaiter().GetResult();
                var conn = Guid.NewGuid();
                var secret = Guid.NewGuid();
                config.Enabled = true;
                config.DefaultId = conn;
                config.Connections.Add(conn, new LlmStoredConnection(conn, new LlmConnectionSettings
                {
                    DisplayName = "旧隔离连接",
                    BaseUrl = "http://127.0.0.1:1",
                    Model = "fixture-local-model"
                }, secret));
                config.Secrets.Add(secret, new LlmConnectionSecrets("fixture-only-key", null, null));
                foreach (string name in new[] { ProfileName, OtherName })
                {
                    var profile = Profile(host, name);
                    config.Bindings.Add(Tuple.Create(profile.OwnerId, profile.Id), conn);
                    var process = Guid.NewGuid();
                    var entries = new[]
                    {
                        new LlmHistoryEntry(Guid.NewGuid(), "user", OldOrder, DateTimeOffset.UtcNow),
                        new LlmHistoryEntry(Guid.NewGuid(), "result", "已受理，等待继续钓鱼。", DateTimeOffset.UtcNow,
                            LlmHistoryPresentation.Result, process)
                    };
                    store.SaveHistoryAsync(profile.OwnerId, profile.Id, entries).GetAwaiter().GetResult();
                    store.SaveHistoryAsync(profile.OwnerId, profile.Id, entries).GetAwaiter().GetResult();
                }
                store.SaveAsync(config).GetAwaiter().GetResult();
                store.SaveAsync(config).GetAwaiter().GetResult();
            }
            Console.WriteLine("PASS ordinary seed: two profile archives and enabled historical model data with backup copies.");
        }

        private static void Verify(object context, string root, string history, Dictionary<string, string> before, Harmony sentinel)
        {
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            var shell = Get(context, "Shell");
            var window = Get(shell, "CompanionUi");
            NativeQuickItemChecks.Until(() => { Update(context); return (bool)Get(archive, "Ready"); });
            var profile = Profile(host, ProfileName);
            var other = Profile(host, OtherName);
            Require((bool)Call(host, "Join", profile.Id), "ordinary runtime joins the saved body: " + Get(host, "Feedback"));
            NativeQuickItemChecks.Until(() => { Update(context); return ((IDictionary)Get(host, "actors")).Contains(profile.Id); });
            var actor = ((IDictionary)Get(host, "actors"))[profile.Id];
            Require(GetOptional(actor, "Body") is Player && GetOptional(host, "ChatConnections") == null &&
                GetOptional(host, "chatTransport") == null && GetOptional(host, "chatStore") == null,
                "ordinary composition retains the body and creates no model service or chat store");
            Require(GetOptional(context, "Blueprint") != null && GetOptional(context, "Fishing") != null,
                "ordinary blueprint and fishing are both composed");

            // The hotkey now immediately prepares the independent window.
            // Supply its actual CPU admission inputs before issuing the key.
            FiniteCostChecks.SetCpuFont(10);
            Terraria.GameContent.TextureAssets.MagicPixel = NativeTargetMotionInputChecks.CpuTexture(1,1);
            Main.screenWidth = 900;
            Main.screenHeight = 640;
            Main.UIScale = 1;
            Terraria.GameInput.PlayerInput.CacheOriginalScreenDimensions();
            var state = Get(shell, "State");
            var renderer = Get(shell, "renderer");
            Call(renderer, "RefreshResources");
            Call(renderer, "Prepare", state, 900f, 640f, 1f);
            Require(HotkeyChord.TryParse("J", out var chord, out _), "fixture has a valid hotkey chord");
            var input = Get(context, "Input");
            Set(input, "gameWindow", (Func<IntPtr>)(() => new IntPtr(1)));
            Set(input, "foregroundWindow", (Func<IntPtr>)(() => new IntPtr(1)));
            Set(input, "ReadOnlyKeyboardSource", (Func<Microsoft.Xna.Framework.Input.KeyboardState>)(() => Main.keyState));
            FocusHelper.IsSelectedApplication = true;
            Set(shell, "LayersReady", true);
            Set(state, "Ready", true);
            NativeQuickItemChecks.Sample(input, Array.Empty<Microsoft.Xna.Framework.Input.Keys>());
            NativeQuickItemChecks.Sample(input, Array.Empty<Microsoft.Xna.Framework.Input.Keys>());
            Main.LocalPlayer.mouseInterface = false;
            Main.LocalPlayer.lastMouseInterface = false;
            Require((bool)Get(shell, "CanToggleCompanionsFromHotkey"),
                "ordinary management hotkey fixture satisfies the real Shell admission gates");
            // CPU admission has no graphics device or Main.LoadItem.
            // CompanionConfigVisual covers the rendered icon collection.
            var icons = Terraria.GameContent.TextureAssets.Item;
            Terraria.GameContent.TextureAssets.Item = Array.Empty<ReLogic.Content.Asset<Microsoft.Xna.Framework.Graphics.Texture2D>>();
            try { Call(shell, "ToggleCompanionsFromHotkey", chord); }
            finally { Terraria.GameContent.TextureAssets.Item = icons; }
            Require((bool)Get(window, "Visible"), "ordinary management hotkey opens the same window");
            Call(window, "SelectProfile", profile.Id);
            Call(window, "SelectPage", 2);
            Call(window, "SelectPage", 3);
            Call(window, "PrepareLayout", Matrix.Identity, new Vector2(900, 640));
            var keys = ((IEnumerable)Get(window, "controls")).Cast<object>().Select(control => (string)Get(control, "Key")).ToArray();
            Require(keys.Any(key => key.StartsWith("inventory/", StringComparison.Ordinal)) &&
                new[] { "configuration-general/", "configuration-action/", "configuration-fishing/" }
                    .All(tabKey => keys.Any(key => key.StartsWith(tabKey, StringComparison.Ordinal))) &&
                !keys.Any(key => key.StartsWith("chat/", StringComparison.Ordinal) || key.StartsWith("model/", StringComparison.Ordinal)) &&
                (int)Get(window, "page") == 0, "the actual navigator exposes ordinary pages only and rejects stale direct page selection");
            Call(window, "SelectPage", 1);
            Require((int)Get(window, "page") == 1, "ordinary configuration page is selectable");
            var offered = new LlmConnections(Array.Empty<LlmPreset>(), null, null);
            Call(host, "ConfigureChat", offered, null, null);
            var view = Call(host, "GetChat", profile.OwnerId, profile.Id);
            object[] send = { profile.OwnerId, profile.Id, OldOrder, null };
            Require(!(bool)Get(view, "CanSend") && !((IEnumerable)Get(view, "Entries")).Cast<object>().Any() &&
                !(bool)Call(host, "SendChat", send) && !(bool)Call(host, "RestartChatContext", profile.OwnerId, profile.Id) &&
                !(bool)Call(host, "ClearChat", profile.OwnerId, profile.Id), "ordinary direct model configuration and historical replay are unavailable");
            for (int i = 0; i < 32; i++) Update(context);
            Require(Volatile.Read(ref transportCalls) == 0 && Volatile.Read(ref modelReads) == 0 &&
                ((IList)Get(host, "chatRuns")).Count == 0 && ((IDictionary)Get(host, "chats")).Count == 0 &&
                ((IDictionary)Get(host, "taskLedger")).Count == 0 && GetOptional(actor, "TaskWork") == null && GetOptional(actor, "Fishing") == null,
                "enabled old settings and historical order create no chat, fallback plan, task, or automatic fishing");
            var unchanged = Snapshot(history);
            Require(before.Count == unchanged.Count && before.All(row => unchanged.TryGetValue(row.Key, out var hash) && row.Value == hash),
                "ordinary load, entry, update and direct chat attempts preserve every old data byte and file");

            Require((bool)Call(host, "DeleteCompanion", profile.OwnerId, profile.Id, (long)Get(host, "session")),
                "explicit deletion of the selected character is accepted");
            var hotkeys = Get(shell, "hotkeys");
            NativeQuickItemChecks.Until(() =>
            {
                Update(context);
                Call(Get(hotkeys, "CompanionSettings"), "PollDeletions", host, Get(hotkeys, "Bindings"), Guid.Empty);
                return (bool)Call(archive, "IsDeletionComplete", profile.Id);
            });
            Require(Volatile.Read(ref modelReads) == 0 && Volatile.Read(ref transportCalls) == 0,
                "explicit deletion uses only its historical cleanup path and never opens a runtime connection or transcript reader");
            var after = Snapshot(history);
            string prefix = Path.Combine("history", profile.OwnerId.ToString("N"), profile.Id.ToString("N") + ".json");
            Require(before.Where(row => row.Key != "connections.json" && !row.Key.StartsWith(prefix, StringComparison.Ordinal))
                .All(row => after.TryGetValue(row.Key, out var hash) && row.Value == hash),
                "explicit deletion leaves another character, shared credentials and public settings backup byte-identical");
            sentinel.Unpatch(AccessTools.Method(typeof(LlmFileStore), nameof(LlmFileStore.LoadAsync)), HarmonyPatchType.Prefix, sentinel.Id);
            sentinel.Unpatch(AccessTools.Method(typeof(LlmFileStore), nameof(LlmFileStore.LoadChatArchiveAsync)), HarmonyPatchType.Prefix, sentinel.Id);
            using (var store = new LlmFileStore(root))
            {
                var remaining = store.LoadAsync().GetAwaiter().GetResult();
                Require(remaining.Enabled && remaining.Connections.Count == 1 && remaining.Secrets.Count == 1 &&
                    !remaining.Bindings.ContainsKey(Tuple.Create(profile.OwnerId, profile.Id)) &&
                    remaining.Bindings.ContainsKey(Tuple.Create(other.OwnerId, other.Id)) &&
                    store.LoadHistoryAsync(profile.OwnerId, profile.Id).GetAwaiter().GetResult().Count == 0 &&
                    store.LoadHistoryAsync(other.OwnerId, other.Id).GetAwaiter().GetResult().Any(entry => entry.Text == OldOrder),
                    "explicit removal clears only the deleted profile's history and binding");
            }
            Console.WriteLine("PASS ordinary cold runtime: no model navigation, replay, store reads or transport. Old bytes retained until explicit single-profile deletion.");
        }
    }
}
