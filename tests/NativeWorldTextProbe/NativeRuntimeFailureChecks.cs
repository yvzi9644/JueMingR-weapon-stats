using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.HiddenFeatures;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.GameInput;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;
using JourneyFixture = NativeWorldTextProbe.NativeJourneyCloseAdmissionChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeRuntimeFailureChecks
    {
        private const BindingFlags Flags = JourneyFixture.Flags;
        private static void Require(bool condition, string message) { JourneyFixture.Require(condition, message); }
        private static FileStream heldEvidence;
        private static bool fifthEntered, fifthIoFailed, toolsAvailable, fishingAvailable, combatAvailable, whipReady;
        internal static void RunInitial(object context)
        {
            Type worker = context.GetType().DeclaringType;
            NativeStartupHookChecks.Run(worker.Assembly);
            Type writer = worker.Assembly.GetType("JueMingR.TerrariaHost.EvidenceWriter", true);
            string path = (string)Get(context, "EvidencePath"), package = (string)Get(context, "PackageId");
            string utc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            File.WriteAllText(path, "PHASE0S|1|" + package + "|01|TERRARIA_ASSEMBLY_READY|" + utc + "|1" + Environment.NewLine);
            writer.GetMethod("AppendEvent", Flags).Invoke(null, new object[] { path, package, 2, "HARMONY_READY" });
            writer.GetMethod("AppendEvent", Flags).Invoke(null, new object[] { path, package, 3, "HOOK_INSTALLED" });
            var values = new Dictionary<string, object>();
            foreach (string field in new[] { "postfixContext", "hookCommitted", "postfixGate", "handoffGate", "biomeFeatureFailed", "f5LayersReady" })
                values[field] = worker.GetField(field, Flags).GetValue(null);
            var fault = new Harmony("JueMingR.Tests.SharedRuntimeFifthEvent"); fifthEntered = fifthIoFailed = false;
            toolsAvailable = fishingAvailable = combatAvailable = whipReady = false;
            try
            {
                fault.Patch(writer.GetMethod("AppendEvent", Flags), prefix: new HarmonyMethod(typeof(NativeRuntimeFailureChecks), nameof(BeforeAppend)), finalizer: new HarmonyMethod(typeof(NativeRuntimeFailureChecks), nameof(AfterAppend)));
                worker.GetField("postfixContext", Flags).SetValue(null, context); worker.GetField("hookCommitted", Flags).SetValue(null, 1);
                worker.GetField("postfixGate", Flags).SetValue(null, 0); worker.GetField("handoffGate", Flags).SetValue(null, 0);
                worker.GetField("biomeFeatureFailed", Flags).SetValue(null, 0); worker.GetField("f5LayersReady", Flags).SetValue(null, false);
                var layers = new List<GameInterfaceLayer>();
                foreach (string name in new[] { "Vanilla: Ingame Options", "Vanilla: Achievement Complete Popups", "Vanilla: Cursor", "Vanilla: Mouse Over", "Vanilla: Interface Logic 4" })
                    layers.Add(new LegacyGameInterfaceLayer(name, () => true, InterfaceScaleType.UI));
                var incomplete = new List<GameInterfaceLayer>(layers);
                incomplete.RemoveAt(incomplete.Count - 1);
                worker.GetMethod("EnsureF5Layers", Flags).Invoke(null, new object[] { incomplete });
                Require(incomplete.Count == layers.Count - 1 && !(bool)worker.GetField("f5LayersReady", Flags).GetValue(null),
                    "missing final anchor cannot leave an unbalanced pointer begin layer");
                worker.GetMethod("Postfix", Flags).Invoke(null, new object[] { layers });
                Require((bool)worker.GetField("f5LayersReady", Flags).GetValue(null) && GetOptional(context, "PendingLayerFailure") == null,
                    "a later complete native layer list restores readiness before shell handoff");
                Require(fifthEntered && fifthIoFailed && Get(context, "Journey") != null && Get(context, "Shell") != null,
                    "fifth event fails in the real FileStream open after complete composition, not before Journey exists");
                Require(toolsAvailable && fishingAvailable && combatAvailable,
                    "Tools and both dependent availability snapshots are true before the fifth-event failure");
                Require(whipReady, "automatic whip switch is ready with its five ordered callbacks before handoff");
                object runtime = Get(Get(context, "Runtime"), "SharedRuntime");
                Require((long)Get(runtime, "Generation") == 0, "initial failure scene has no existing Journey or session baseline");
                JourneyFixture.Prepare(context);
                object journey = Get(context, "Journey");
                // This is the same command owner used by the hidden row and
                // binding. Unlock after the failed handoff cannot resurrect it.
                Call(Get(context, "Shell"), "ToggleJourneyFromHotkey");
                Require(!(bool)Get(journey, "IsActive") && !(bool)Get(journey, "CanEnable"), "fifth-event failure remains terminal through later real Update/Shell/Journey consumers");
                Require((bool)Get(Get(context, "Shell"), "Failed"), "common failure closes the shared Shell");
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData("other-isolated-world.wld", false) { UniqueId = Guid.NewGuid() };
                Call(context, "UpdateRuntime");
                Require(!(bool)Get(runtime, "IsSessionActive") && !(bool)Call(journey, "SetEnabled", true), "new world cannot restart a failed shared runtime");
                NativeFaultReportChecks.Run(context);
                Console.WriteLine("PASS shared initial failure: real fifth append IO fault, complete composition, no prior baseline and terminal later Update/commands/new world.");
            }
            finally
            {
                heldEvidence?.Dispose(); heldEvidence = null;
                fault.Unpatch(writer.GetMethod("AppendEvent", Flags), HarmonyPatchType.All, fault.Id);
                foreach (var value in values) worker.GetField(value.Key, Flags).SetValue(null, value.Value);
            }
        }

        internal static void RunActive(object context)
        {
            JourneyFixture.Prepare(context); object journey = Get(context, "Journey"), runtime = Get(Get(context, "Runtime"), "SharedRuntime");
            ExerciseMouseRecovery(context);
            ExerciseOptionalCallbacks(context, runtime);
            var gestures = new NativeProcessingGestureChecks(context, true);
            Require((bool)Call(journey, "SetEnabled", true), "running scene owns a real Journey baseline before fault");
            var god = CreativePowerManager.Instance.GetPower<CreativePowers.GodmodePower>();
            bool baseline = god.IsEnabledForPlayer(Main.myPlayer); god.SetEnabledState(Main.myPlayer, !baseline);
            Type worker = context.GetType().DeclaringType;
            worker.GetMethod("HandlePostfixFailure", Flags).Invoke(null, new object[] { context, "RUNTIME", new IOException("controlled shared callback fault") });
            Require(!(bool)Get(journey, "IsActive") && god.IsEnabledForPlayer(Main.myPlayer) == baseline,
                "running common failure ends active Journey and returns its personal baseline");
            gestures.CheckRelease(true);
            JourneyFixture.Frame(context); Call(Get(context, "Shell"), "ToggleJourneyFromHotkey");
            Require(!(bool)Get(runtime, "IsSessionActive") && !(bool)Get(journey, "IsActive"), "post-fault input and update never activate a new Journey");
            Console.WriteLine("PASS running shared failure: existing Journey personal baseline returned and later input/updates remain terminal.");
        }
        private static void ExerciseMouseRecovery(object context)
        {
            object input = Get(context, "Input"), shell = Get(context, "Shell");
            var hotkeys = (HotkeyInput)Get(input, "Hotkeys");
            var hooks = input.GetType().Assembly.GetType("JueMingR.TerrariaHost.Input.HostInputHooks", true);
            var state = hooks.GetField("state", Flags);
            var oldState = state.GetValue(null);
            var mouse = hooks.GetMethod("MousePostfix", Flags);
            var fields = new[] { "ClaimsMapPointer", "ClaimsUiMouse", "ClaimsReadOnlyGesture", "ReadOnlyGestureDemand" };
            var original = new Dictionary<string, object>();
            foreach (string field in fields) original[field] = GetOptional(input, field);
            bool Sample(int button)
            {
                Call(input, "BeginUpdate");
                var off = ButtonState.Released;
                PlayerInput.MouseInfo = new MouseState(200, 200, 0, button == 1 ? ButtonState.Pressed : off,
                    off, off, button == 4 ? ButtonState.Pressed : off, off);
                var tokens = new List<string> { "Space", "Mouse5" };
                if (button != 0) tokens.Add("Mouse" + button);
                mouse.Invoke(null, new object[] { tokens });
                Require(tokens.Contains("Space") && tokens.Contains("Mouse5"), "mouse filtering leaves independent sources alone");
                if (!(bool)Get(input, "SampleFaulted"))
                {
                    PlayerInput.Triggers.Reset(); PlayerInput.Triggers.Update();
                    Call(input, "AfterMapping"); Main.keyState = default(KeyboardState); Call(input, "AfterKeyboardRefresh");
                }
                return tokens.Contains("Mouse" + button);
            }
            try
            {
                state.SetValue(null, input);
                foreach (string field in fields) Set(input, field, null);
                Sample(0);
                foreach (bool map in new[] { true, false })
                {
                    Set(input, "ClaimsMapPointer", (Func<bool>)(() => map));
                    Set(input, "ClaimsReadOnlyGesture", (Func<int, int, int>)((down, fresh) => fresh));
                    Require(!Sample(1), "the map or read-only picker owns the initial mouse edge");
                    Set(input, "ClaimsMapPointer", (Func<bool>)(() => throw new InvalidOperationException("claim")));
                    Require(!Sample(1) && (bool)Get(input, "SampleFaulted"), "a throwing claim never returns an already held source");
                    Set(input, "ClaimsMapPointer", null); Set(input, "ClaimsReadOnlyGesture", null);
                    Sample(0);
                    Require(!(bool)Get(input, "CanStartActions"), "neutral recovery sample remains consumed");
                    int edges = 0;
                    Set(input, "ClaimsUiMouse", (Func<int, int>)(fresh => { edges |= fresh; return 0; }));
                    Require(Sample(1) && edges == 1 && hotkeys.IsNew(256), "first independent mouse press is both visible and claimable");
                    Sample(0); Set(input, "ClaimsUiMouse", null);
                }

                int calls = 0;
                var registry = new HotkeyRegistry();
                registry.Register(new HotkeyAction("test.failed-mouse", "故障按键", HotkeyContext.Gameplay,
                    () => true, () => { calls++; throw new InvalidOperationException("mouse action"); }));
                Require(HotkeyChord.TryParse("Mouse4", out var chord, out var reason), "mouse fixture: " + reason);
                var path = Path.Combine((string)Get(context, "gameDirectory"), "failed-mouse.json");
                using (var bindings = new HotkeyBindings(registry, new AtomicFileDocument(path, 65536, true),
                    new Dictionary<string, HotkeyChord> { { "test.failed-mouse", chord } }))
                {
                    NativeQuickItemChecks.Until(() => { bindings.Poll(); return bindings.Loaded; });
                    var failure = (Action<Exception, bool, int>)Get(shell, "hotkeyFailure");
                    Require(Sample(4), "the mouse shortcut starts with an independent press");
                    bindings.Dispatch(hotkeys, HotkeyContext.SinglePlayer, true, onFailure: failure);
                    Require(calls == 1 && !hotkeys.IsNew(259) && !Sample(4), "the real shell callback retains the consumed primary through a hold");
                    bindings.Dispatch(hotkeys, HotkeyContext.SinglePlayer, true, onFailure: failure);
                    Require(calls == 1, "no repeated mouse command");
                    Sample(0);
                    Require(Sample(4) && hotkeys.IsNew(259), "a new Mouse4 edge is available after release");
                    Sample(0);
                }
                Set(input, "ClaimsUiMouse", (Func<int, int>)(fresh => fresh));
                Require(!Sample(1), "UI owns this primary");
                Set(input, "ClaimsMapPointer", (Func<bool>)(() => throw new InvalidOperationException("claim after UI")));
                Require(!Sample(1) && (bool)Get(input, "SampleFaulted"), "failed map sampling preserves the existing UI tail");
                Set(input, "ClaimsMapPointer", null); Set(input, "ClaimsUiMouse", null);
                Sample(0); Require(Sample(1), "recovered UI tail does not suppress a fresh native press"); Sample(0);
            }
            finally
            {
                foreach (var entry in original) Set(input, entry.Key, entry.Value);
                state.SetValue(null, oldState);
            }
        }

        private static int pollAttempts, inputAttempts, browserAttempts, healthyInputs;
        private static int footprintAttempts, landmarkAttempts;
        private static bool inject;
        private static void FootprintFault() { footprintAttempts++; if (inject) throw new InvalidOperationException("playback input"); }
        private static void ObserveLandmarks() { landmarkAttempts++; }
        private static void PollFault() { pollAttempts++; if (inject) throw new InvalidOperationException("isolated poll"); }
        private static void InputFault() { inputAttempts++; if (inject) throw new InvalidOperationException("isolated input"); }
        private static void BrowserFault() { browserAttempts++; if (inject) throw new InvalidOperationException("isolated browser"); }
        private static void ObserveLastInput() { healthyInputs++; }

        private static void ExerciseOptionalCallbacks(object context, object runtime)
        {
            Type worker = context.GetType().DeclaringType;
            object browser = Get(context, "Browser"), input = Get(context, "Input");
            var fault = new Harmony("JueMingR.Tests.OptionalCallbacks");
            var saved = worker.GetField("postfixContext", Flags).GetValue(null);
            var committed = worker.GetField("hookCommitted", Flags).GetValue(null);
            var postfix = worker.GetMethod("InputPostfix", Flags);
            var originals = new List<MethodInfo>();
            void Patch(object target, string name, string prefix)
            {
                MethodInfo method = target.GetType().GetMethod(name, Flags);
                originals.Add(method);
                fault.Patch(method, prefix: new HarmonyMethod(typeof(NativeRuntimeFailureChecks), prefix));
            }
            try
            {
                worker.GetField("postfixContext", Flags).SetValue(null, context);
                worker.GetField("hookCommitted", Flags).SetValue(null, 1);
                Patch(Get(context, "Labels"), "PollPreferences", nameof(PollFault));
                Patch(Get(browser, "Targets"), "ProcessInput", nameof(InputFault));
                Patch(browser, "Update", nameof(BrowserFault));
                Patch(Get(context, "Afk"), "Sample", nameof(ObserveLastInput));
                object footprints = Get(Get(context, "Footprints"), "Layer");
                object landmarks = Get(Get(context, "MapFeatures"), "LandmarkLayer");
                Patch(footprints, "ProcessInput", nameof(FootprintFault));
                Patch(landmarks, "ProcessInput", nameof(ObserveLandmarks));
                footprintAttempts = landmarkAttempts = 0;
                pollAttempts = inputAttempts = browserAttempts = healthyInputs = 0;
                inject = true;
                ulong start = (ulong)Get(context, "updateTick");
                for (int i = 0; i < 32; i++)
                {
                    Call(input, "BeginUpdate"); Call(input, "AfterMapping");
                    Main.keyState = default(KeyboardState);
                    postfix.Invoke(null, null);
                    Call(context, "UpdateRuntime");
                }
                Require(inputAttempts == 1 && browserAttempts == 1 && pollAttempts == 1 && healthyInputs == 32 &&
                    (ulong)Get(context, "updateTick") == start + 32 && !(bool)Get(context, "RuntimeFailed") &&
                    !(bool)Get(Get(context, "Shell"), "Failed"), "faulty callbacks stop after one attempt without skipping later input, shell or updates");
                Require(footprintAttempts == 1 && landmarkAttempts == 32 &&
                    ((Func<bool>)Get(footprints, "InputPaused"))() && !((Func<bool>)Get(landmarks, "InputPaused"))(),
                    "only the failed playback bar loses input, hit testing and publication");
                Call(footprints, "Update");
                Require(!(bool)Get(footprints, "shown") && !(bool)Call(footprints, "ClaimsPointer"),
                    "paused playback cannot recreate a dead mouse owner");
                var keys = (HotkeyInput)Get(input, "Hotkeys");
                var sample = new bool[HotkeyChord.KeyCount]; sample[256] = true;
                keys.Update(sample, true); Set(input, "OwnedMouseMask", 1);
                Require(keys.IsNew(256), "fixture starts from a fresh landmark-owned edge");
                Call(context, "DispatchInput");
                Require(!keys.IsNew(256), "a paused playback bar never leaks a sibling map edge to later consumers");
                Set(input, "OwnedMouseMask", 0); sample[256] = false; keys.Update(sample, true);
                inject = false;
                Call(runtime, "InvalidateSession");
                JourneyFixture.Frame(context); JourneyFixture.Frame(context);
                postfix.Invoke(null, null);
                Require(inputAttempts > 1 && browserAttempts > 1 && pollAttempts > 1 && footprintAttempts > 1 &&
                    !((Func<bool>)Get(footprints, "InputPaused"))() && (bool)Get(runtime, "IsSessionActive"),
                    "new trusted session re-admits the optional pumps without a process restart");
                Call(input, "RejectSample", "fixture", new InvalidOperationException("partial native sample"));
                Require(!(bool)Get(input, "CanStartActions"), "partial input revokes the original sample");
                JourneyFixture.Frame(context, new[] { Keys.F5 });
                Require(!(bool)Get(input, "CanStartActions"), "a held key is not release evidence");
                JourneyFixture.Frame(context); JourneyFixture.Frame(context);
                Require((bool)Get(input, "CanStartActions"), "a fresh sample after trusted neutral can run");
            }
            finally
            {
                foreach (var method in originals) fault.Unpatch(method, HarmonyPatchType.All, fault.Id);
                worker.GetField("postfixContext", Flags).SetValue(null, saved);
                worker.GetField("hookCommitted", Flags).SetValue(null, committed);
            }
        }

        private static void BeforeAppend(string __0, int __2, MethodBase __originalMethod)
        {
            if (__2 != 5) return;
            fifthEntered = true;
            var worker = __originalMethod.DeclaringType.Assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker", true);
            object context = worker.GetField("postfixContext", Flags).GetValue(null);
            toolsAvailable = (bool)Get(Get(context, "Tools"), "Available");
            fishingAvailable = (bool)Get(Get(context, "Fishing"), "Available");
            combatAvailable = (bool)Get(Get(context, "Combat"), "Available");
            whipReady = (bool)Get(Get(Get(context, "Combat"), "WhipSwitch"), "Ready") &&
                NativeStartupHookChecks.HasWhipCallbacks();
            heldEvidence = new FileStream(__0, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        private static Exception AfterAppend(Exception __exception)
        {
            if (heldEvidence != null) { fifthIoFailed |= __exception is IOException; heldEvidence.Dispose(); heldEvidence = null; }
            return __exception;
        }
    }
}
