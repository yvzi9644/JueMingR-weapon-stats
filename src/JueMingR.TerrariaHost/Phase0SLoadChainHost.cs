using System;
using JueMingR.Platform.Hotkeys;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.Biomes;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Settings;
using Microsoft.Xna.Framework;
using Terraria.UI;

namespace JueMingR.TerrariaHost
{
    public static class Phase0SLoadChainHost
    {
        private const string HarmonyAssemblyFullName =
            "0Harmony, Version=2.4.2.0, Culture=neutral, PublicKeyToken=null";
        private const string WorkerTypeName = "JueMingR.TerrariaHost.Phase0SHarmonyWorker";
        private const string ReLogicAssemblyFullName =
            "ReLogic, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";

        private static int installAttempted;
        private static int primaryErrorRecorded;
        private static int cleanupErrorRecorded;

        public static void Install(Assembly targetAssembly, Assembly reLogicAssembly)
        {
            if (Interlocked.CompareExchange(ref installAttempted, 1, 0) != 0)
            {
                return;
            }

            RuntimeManifest manifest = null;
            string evidencePath = null;
            string stage = "HOST_VALIDATE";
            string code = "IDENTITY_MISMATCH";
            try
            {
                string baseDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                string sidecarDirectory = Path.GetDirectoryName(Path.GetFullPath(typeof(Phase0SLoadChainHost).Assembly.Location));
                string manifestPath = Path.Combine(sidecarDirectory, "phase-0-s-runtime.manifest");
                manifest = RuntimeManifest.Read(manifestPath);
                evidencePath = Path.Combine(sidecarDirectory, manifest.EvidenceFileName);

                Assembly executingAssembly = Assembly.GetExecutingAssembly();
                string hostPath = Path.Combine(sidecarDirectory, "JueMingR.TerrariaHost.dll");
                AssemblyIdentity.VerifyUniqueLoaded(
                    executingAssembly,
                    hostPath,
                    manifest.HostAssemblySimpleName,
                    manifest.HostAssemblyVersion,
                    manifest.HostAssemblyMvid,
                    manifest.HostAssemblySha256);

                string targetPath = Path.Combine(baseDirectory, "Terraria.exe");
                AssemblyIdentity.VerifyGameTarget(targetAssembly,targetPath);

                AssemblyIdentity.VerifyReLogicBinding(
                    targetAssembly,
                    reLogicAssembly,
                    manifest);

                stage = "HARMONY_LOAD";
                code = "PRELOADED";
                if (AssemblyIdentity.CountLoaded(manifest.HarmonyAssemblySimpleName) != 0)
                {
                    throw new InvalidOperationException("Harmony was loaded before the Phase 0-S identity gate.");
                }

                string harmonyPath = Path.Combine(sidecarDirectory, "0Harmony.dll");
                code = "IDENTITY_MISMATCH";
                AssemblyIdentity.VerifyFileNameAndVersion(
                    harmonyPath,
                    manifest.HarmonyAssemblySimpleName,
                    manifest.HarmonyAssemblyVersion);
                AssemblyIdentity.VerifyFileHash(harmonyPath, manifest.HarmonyAssemblySha256);

                Assembly harmonyAssembly = Assembly.Load(new AssemblyName(HarmonyAssemblyFullName));
                code = "NOT_UNIQUE";
                AssemblyIdentity.VerifyUniqueLoaded(
                    harmonyAssembly,
                    harmonyPath,
                    manifest.HarmonyAssemblySimpleName,
                    manifest.HarmonyAssemblyVersion,
                    manifest.HarmonyAssemblyMvid,
                    manifest.HarmonyAssemblySha256);

                stage = "HARMONY_LOAD";
                code = "APPEND_FAILED";
                EvidenceWriter.AppendEvent(evidencePath, manifest.PackageId, 2, "HARMONY_READY");

                stage = "PATCH";
                code = "PATCH_FAILED";
                Type workerType = executingAssembly.GetType(WorkerTypeName, true, false);
                MethodInfo workerInstall = workerType.GetMethod(
                    "Install",
                    BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly,
                    null,
                    new[] { typeof(RuntimeManifest), typeof(Assembly), typeof(Assembly) },
                    null);
                if (workerInstall == null ||
                    workerInstall.ReturnType != typeof(void) ||
                    workerInstall.IsGenericMethod ||
                    workerInstall.ContainsGenericParameters)
                {
                    throw new InvalidOperationException("The fixed Phase 0-S Harmony worker entry is invalid.");
                }

                workerInstall.Invoke(null, new object[] { manifest, targetAssembly, harmonyAssembly });
            }
            catch (Exception exception)
            {
                TryRecordPrimaryError(
                    evidencePath,
                    manifest == null ? null : manifest.PackageId,
                    stage,
                    code,
                    exception);
                throw;
            }
        }

        internal static void TryRecordPatchFailure(
            string evidencePath,
            string packageId,
            Exception primaryException,
            Exception cleanupException)
        {
            TryRecordPrimaryError(
                evidencePath,
                packageId,
                "PATCH",
                "PATCH_FAILED",
                primaryException);
            if (cleanupException != null &&
                Interlocked.CompareExchange(ref cleanupErrorRecorded, 1, 0) == 0)
            {
                Exception effective = EffectiveException(cleanupException);
                EvidenceWriter.TryAppendError(
                    evidencePath,
                    packageId,
                    "PATCH_CLEANUP",
                    "CLEANUP_FAILED",
                    effective.GetType().Name,
                    GetSafeMissingAssemblyIdentity(effective),
                    true);
            }
        }

        internal static void TryRecordPrimaryError(
            string evidencePath,
            string packageId,
            string stage,
            string code,
            Exception exception)
        {
            if (evidencePath == null || packageId == null ||
                Interlocked.CompareExchange(ref primaryErrorRecorded, 1, 0) != 0)
            {
                return;
            }

            Exception effective = EffectiveException(exception);
            EvidenceWriter.TryAppendError(
                evidencePath,
                packageId,
                stage,
                code,
                effective.GetType().Name,
                GetSafeMissingAssemblyIdentity(effective),
                false);
        }

        private static Exception EffectiveException(Exception exception)
        {
            while (exception is TargetInvocationException && exception.InnerException != null)
            {
                exception = exception.InnerException;
            }

            return exception;
        }

        private static string GetSafeMissingAssemblyIdentity(Exception exception)
        {
            FileNotFoundException missing = exception as FileNotFoundException;
            return missing != null &&
                String.Equals(missing.FileName, ReLogicAssemblyFullName, StringComparison.Ordinal)
                ? missing.FileName
                : null;
        }
    }

    internal static partial class Phase0SHarmonyWorker
    {
        private static int hookCommitted;
        private static int postfixGate;
        private static int handoffGate;
        private static int biomeFeatureFailed;
        private static bool f5LayersReady;
        private static Rendering.WorldLayerStatus entityLayerStatus;
        private static PostfixContext postfixContext;

        private const string BiomeLayerName = "JueMingR: Biome Display";
        private const string BiomeLayerAnchorName = "Vanilla: Map / Minimap";

        internal static void Install(
            RuntimeManifest manifest,
            Assembly targetAssembly,
            Assembly harmonyAssembly)
        {
            if (!ReferenceEquals(typeof(Harmony).Assembly, harmonyAssembly) ||
                AssemblyIdentity.CountLoaded(manifest.HarmonyAssemblySimpleName) != 1)
            {
                throw new InvalidOperationException("The Harmony worker is not bound to the verified assembly.");
            }

            MethodInfo targetMethod = ResolveTargetMethod(manifest, targetAssembly);
            MethodInfo drawSetupMethod = ResolveDrawSetupMethod(targetAssembly);
            MethodInfo inputMethod = ResolveF5Target(targetAssembly, "DoUpdate_HandleInput", Type.EmptyTypes);
            MethodInfo npcHoverMethod = ResolveF5Target(targetAssembly, "HoverOverNPCs", new[] { typeof(Rectangle) });
            MethodInfo[] inputTargets = Input.HostInputHooks.Resolve(targetAssembly);
            MethodInfo updatePrefixMethod = typeof(Phase0SHarmonyWorker).GetMethod("UpdatePrefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo inputPostfixMethod = typeof(Phase0SHarmonyWorker).GetMethod("InputPostfix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo inputPrefixMethod = typeof(Phase0SHarmonyWorker).GetMethod("InputPrefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo npcHoverPrefixMethod = typeof(Phase0SHarmonyWorker).GetMethod("NpcHoverPrefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo postfixMethod = typeof(Phase0SHarmonyWorker).GetMethod(
                "Postfix",
                BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly,
                null,
                new[] { typeof(List<GameInterfaceLayer>) },
                null);
            if (postfixMethod == null || postfixMethod.ReturnType != typeof(void))
            {
                throw new InvalidOperationException("The fixed Phase 0-S postfix is invalid.");
            }
            MethodInfo drawSetupPostfixMethod = typeof(Phase0SHarmonyWorker).GetMethod(
                "DrawSetupPostfix",
                BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly,
                null,
                new[] { typeof(List<GameInterfaceLayer>) },
                null);
            if (drawSetupPostfixMethod == null || drawSetupPostfixMethod.ReturnType != typeof(void))
            {
                throw new InvalidOperationException("The fixed Phase 0-T draw setup postfix is invalid.");
            }

            string evidencePath = Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(typeof(Phase0SLoadChainHost).Assembly.Location)),
                manifest.EvidenceFileName);
            // Install has already verified the exact target assembly and path.
            postfixContext = new PostfixContext(manifest.PackageId, evidencePath,
                Path.GetDirectoryName(Path.GetFullPath(targetAssembly.Location)),manifest.HostAssemblySha256);

            Harmony harmony = new Harmony(manifest.PatchOwner);
            bool patchAttempted = false;
            try
            {
                patchAttempted = true;
                harmony.Patch(
                    targetMethod,
                    new HarmonyMethod(updatePrefixMethod),
                    new HarmonyMethod(postfixMethod),
                    null,
                    null);
                VerifyExactPatchInfo(targetMethod, postfixMethod, manifest.PatchOwner, additionalPrefix: updatePrefixMethod);
                harmony.Patch(
                    drawSetupMethod,
                    null,
                    new HarmonyMethod(drawSetupPostfixMethod),
                    null,
                    null);
                VerifyExactPatchInfo(drawSetupMethod, drawSetupPostfixMethod, manifest.PatchOwner);
                harmony.Patch(inputMethod, new HarmonyMethod(inputPrefixMethod), new HarmonyMethod(inputPostfixMethod), null, null);
                VerifyExactPatchInfo(inputMethod, inputPostfixMethod, manifest.PatchOwner, additionalPrefix: inputPrefixMethod);
                harmony.Patch(npcHoverMethod, new HarmonyMethod(npcHoverPrefixMethod), null, null, null);
                VerifyExactPatchInfo(npcHoverMethod, npcHoverPrefixMethod, manifest.PatchOwner, true);
                Input.HostInputHooks.Install(harmony, inputTargets, postfixContext.Input);
                // Menu generation precedes any world Session. Optional preview
                // hooks bind here, after assembly readiness, under their own owner.
                postfixContext.InstallWorldGenPreview(targetAssembly);
                postfixContext.InstallInformationSources();
                // Publish readiness only after every exact patch and its evidence have succeeded.
                EvidenceWriter.AppendEvent(evidencePath, manifest.PackageId, 3, "HOOK_INSTALLED");
                Volatile.Write(ref hookCommitted, 1);
            }
            catch (Exception primaryException)
            {
                postfixContext?.DisposeInformationSources();
                postfixContext?.DisposeWorldGenPreview();
                Exception cleanupException = null;
                if (patchAttempted)
                {
                    cleanupException = UnpatchTargets(
                        harmony,
                        manifest.PatchOwner,
                        targetMethod,
                        drawSetupMethod, inputMethod, npcHoverMethod);
                    foreach (MethodInfo method in inputTargets)
                    { try { harmony.Unpatch(method, HarmonyPatchType.All, manifest.PatchOwner); } catch (Exception e) { if (cleanupException == null) cleanupException = e; } }
                }

                Phase0SLoadChainHost.TryRecordPatchFailure(
                    evidencePath,
                    manifest.PackageId,
                    primaryException,
                    cleanupException);
                throw;
            }
        }

        private static Exception UnpatchTargets(
            Harmony harmony,
            string owner,
            MethodInfo updateMethod,
            MethodInfo drawSetupMethod, MethodInfo inputMethod, MethodInfo npcHoverMethod)
        {
            Exception firstFailure = null;
            foreach (MethodInfo method in new[] { updateMethod, drawSetupMethod, inputMethod, npcHoverMethod })
            {
                try
                {
                    // Roll back this owner only; unrelated patches are never cleanup targets.
                    harmony.Unpatch(method, HarmonyPatchType.All, owner);
                }
                catch (Exception exception)
                {
                    if (firstFailure == null)
                    {
                        firstFailure = exception;
                    }
                }
            }

            return firstFailure;
        }

        private static MethodInfo ResolveTargetMethod(RuntimeManifest manifest, Assembly targetAssembly)
        {
            Type targetType = targetAssembly.GetType(manifest.TargetTypeName, true, false);
            // Metadata tokens identify the build baseline, not an ABI across
            // game updates. Select the one real declaration by full signature.
            MethodInfo targetMethod=null;
            foreach(var candidate in targetType.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly))
            {
                var args=candidate.GetParameters();
                if(candidate.Name!=manifest.TargetMethodName || candidate.IsStatic || candidate.IsGenericMethod || candidate.ContainsGenericParameters ||
                    candidate.ReturnType!=typeof(void) || args.Length!=1 || args[0].ParameterType!=typeof(GameTime))continue;
                if(targetMethod!=null)throw new InvalidOperationException("The Terraria update ABI is ambiguous.");
                targetMethod=candidate;
            }
            ParameterInfo[] parameters = targetMethod == null
                ? null
                : targetMethod.GetParameters();
            if (targetMethod == null ||
                !ReferenceEquals(targetMethod.DeclaringType, targetType) ||
                !ReferenceEquals(targetMethod.DeclaringType.Assembly, targetAssembly) ||
                !String.Equals(targetMethod.Name, manifest.TargetMethodName, StringComparison.Ordinal) ||
                targetMethod.IsStatic != manifest.TargetMethodIsStatic ||
                targetMethod.ReturnType != typeof(void) ||
                !String.Equals(targetMethod.ReturnType.FullName, manifest.TargetMethodReturnType, StringComparison.Ordinal) ||
                parameters.Length != manifest.TargetMethodParameterCount ||
                parameters.Length != 1 ||
                !String.Equals(
                    parameters[0].ParameterType.FullName,
                    manifest.TargetMethodParameterType,
                    StringComparison.Ordinal) ||
                targetMethod.IsGenericMethod ||
                targetMethod.ContainsGenericParameters ||
                targetMethod.IsAbstract ||
                targetMethod.GetMethodBody() == null)
            {
                throw new InvalidOperationException("The Phase 0-S target method does not match the manifest.");
            }

            byte[] il = targetMethod.GetMethodBody().GetILAsByteArray();
            if (il == null || il.Length == 0)
            {
                throw new InvalidOperationException("The Phase 0-S target method has no managed IL.");
            }

            return targetMethod;
        }

        private static MethodInfo ResolveDrawSetupMethod(Assembly targetAssembly)
        {
            Type mainType = targetAssembly.GetType("Terraria.Main", true, false);
            MethodInfo method = mainType.GetMethod(
                "SetupDrawInterfaceLayers",
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null,
                Type.EmptyTypes,
                null);
            if (method == null ||
                method.IsStatic ||
                method.ReturnType != typeof(void) ||
                method.IsGenericMethod ||
                method.ContainsGenericParameters ||
                method.IsAbstract ||
                method.GetMethodBody() == null)
            {
                throw new InvalidOperationException(
                    "Terraria SetupDrawInterfaceLayers does not match the fixed Phase 0-T shape.");
            }

            byte[] il = method.GetMethodBody().GetILAsByteArray();
            if (il == null || il.Length == 0)
            {
                throw new InvalidOperationException("The Phase 0-T draw setup target has no managed IL.");
            }

            return method;
        }

        private static void VerifyExactPatchInfo(
            MethodInfo targetMethod,
            MethodInfo postfixMethod,
            string expectedOwner, bool prefix = false, MethodInfo additionalPrefix = null)
        {
            Patches patches = Harmony.GetPatchInfo(targetMethod);
            if (patches == null ||
                patches.Owners.Count != 1 ||
                !String.Equals(patches.Owners[0], expectedOwner, StringComparison.Ordinal) ||
                patches.Prefixes.Count != (prefix || additionalPrefix != null ? 1 : 0) ||
                patches.Postfixes.Count != (prefix ? 0 : 1) ||
                patches.Transpilers.Count != 0 ||
                patches.Finalizers.Count != 0 ||
                patches.InnerPrefixes.Count != 0 ||
                patches.InnerPostfixes.Count != 0)
            {
                throw new InvalidOperationException("The Phase 0-S patch set is not exact.");
            }

            Patch postfix = prefix ? patches.Prefixes[0] : patches.Postfixes[0];
            if (additionalPrefix != null && (!String.Equals(patches.Prefixes[0].owner, expectedOwner, StringComparison.Ordinal) ||
                !SameMethod(patches.Prefixes[0].PatchMethod, additionalPrefix)))
                throw new InvalidOperationException("The input prefix owner or method does not match.");
            if (!String.Equals(postfix.owner, expectedOwner, StringComparison.Ordinal) ||
                !SameMethod(postfix.PatchMethod, postfixMethod))
            {
                throw new InvalidOperationException("The Phase 0-S postfix owner or method does not match.");
            }
        }

        private static bool SameMethod(MethodBase left, MethodBase right)
        {
            return left != null &&
                right != null &&
                ReferenceEquals(left.Module, right.Module) &&
                left.MetadataToken == right.MetadataToken;
        }

        private static MethodInfo ResolveF5Target(Assembly targetAssembly, string name, Type[] parameters)
        {
            Type main = targetAssembly.GetType("Terraria.Main", true, false);
            MethodInfo method = main.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, parameters, null);
            if (method == null || method.DeclaringType != main || !method.IsPrivate || method.IsStatic ||
                method.ReturnType != typeof(void) || method.IsGenericMethod || method.ContainsGenericParameters ||
                method.IsAbstract || method.GetMethodBody() == null || method.GetMethodBody().GetILAsByteArray().Length == 0)
                throw new InvalidOperationException("The exact Phase 0-U target shape is unavailable: " + name);
            ParameterInfo[] actual = method.GetParameters();
            if (actual.Length != parameters.Length) throw new InvalidOperationException("F5 target parameter count differs.");
            for (int i = 0; i < actual.Length; i++)
                if (actual[i].ParameterType != parameters[i]) throw new InvalidOperationException("F5 target parameter type differs.");
            return method;
        }

        private static void UpdatePrefix()
        {
            PostfixContext context = postfixContext;
            if (Volatile.Read(ref hookCommitted) != 1 || context == null) return;
#if JMR_INPUT_DIAGNOSTIC
            context.Input.DiagnosticGameplayActive=context.DiagnosticGameplayActive;
#endif
            try { context.Input.BeginUpdate(); }
            catch (Exception error) { context.Input.RejectSample("begin", error); }
            if (!context.Input.IsFocused && context.Shell != null)
            {
                try { context.Shell.CancelForFocusLoss(); }
                catch (Exception error) { context.Shell.FailClosed("focus-loss", error); }
            }
        }

        private static void InputPrefix()
        {
            PostfixContext context = postfixContext;
            if (Volatile.Read(ref hookCommitted) != 1 || context == null || context.RuntimeFailed || context.Shell == null) return;
            context.BeforeSearchInput();
            try { context.Shell.BeforeInput(); }
            catch (Exception error) { context.Shell.FailClosed("before-input", error); }
        }

        private static void InputPostfix()
        {
            PostfixContext context = postfixContext;
            if (Volatile.Read(ref hookCommitted) != 1 || context == null || context.Input.SampleFaulted) return;
            try { context.Input.AfterKeyboardRefresh(); }
            catch (Exception error) { context.Input.RejectSample("keyboard", error); return; }
            // Trusted samples still retire native tails after a common failure.
            if (!context.RuntimeFailed) context.DispatchInput();
#if JMR_INPUT_DIAGNOSTIC
            context.Input.ObserveDiagnostics(3);
#endif
        }

        private static bool NpcHoverPrefix()
        {
            PostfixContext context = postfixContext;
            F5Shell shell = context == null ? null : context.Shell;
            try { return Volatile.Read(ref hookCommitted) != 1 || context == null || context.RuntimeFailed || shell == null || shell.AllowNpcHover(); }
            catch (Exception exception) { if (shell != null) shell.DisableNpcHover(exception); return true; }
        }

        private static void Postfix(List<GameInterfaceLayer> ____gameInterfaceLayers)
        {
            // Main.Update may run after its patch is installed but before the
            // complete hook set commits. That normal window owns no handoff.
            if (Volatile.Read(ref hookCommitted) != 1) return;
            PostfixContext context = postfixContext;
            string stage = "POSTFIX";
            try
            {
                if (context == null)
                {
                    throw new InvalidOperationException("The Phase 0-S postfix context is unavailable.");
                }

                // Claim before handoff so a partial failure cannot trigger another initialization.
                if (Interlocked.CompareExchange(ref postfixGate, 1, 0) == 0)
                {
                    EvidenceWriter.AppendEvent(
                        context.EvidencePath,
                        context.PackageId,
                        4,
                        "MAIN_UPDATE_POSTFIX_FIRED");

                    stage = "HANDOFF";
                    CompleteEmptyHandoffOnce();
                    // Setup may have run before asynchronous patch installation; catch up once here.
                    // Catch-up insertion belongs to the same optional display
                    // boundary as DrawSetup; a missing biome anchor cannot stop
                    // the rest of the shared composition from initializing.
                    try { EnsureBiomeLayerForHandoff(____gameInterfaceLayers); }
                    catch (Exception exception) { DisableBiomeFeature("BIOME_LAYER", exception); }
                    if (____gameInterfaceLayers?.Count > 0) EnsureF5Layers(____gameInterfaceLayers);
                    EnsureEntityLayer(____gameInterfaceLayers, false);
                    context.InitializeRuntime(Volatile.Read(ref biomeFeatureFailed) == 0);
                    EvidenceWriter.AppendEvent(
                        context.EvidencePath,
                        context.PackageId,
                        5,
                        "RUNTIME_HANDOFF_COMPLETE");
                    context.CompleteStartupEvidence();
                }

                stage = "RUNTIME";
                context.UpdateRuntime();
                context.UpdateShell();
            }
            catch (Exception exception)
            {
                HandlePostfixFailure(context, stage, exception);
            }
            context?.ShowFailureNotices();
        }

        private static void HandlePostfixFailure(
            PostfixContext context,
            string stage,
            Exception exception)
        {
            Interlocked.Exchange(ref biomeFeatureFailed, 1);
            if (context != null)
            {
                // Handoff/shared update failure is wider than one renderer.
                context.FailRuntimeClosed();
                context.Report.Report("runtime", stage, exception, "stopped", cleanup: context.RuntimeCleanupFailure ?? context.Runtime?.SharedRuntime.CleanupFailure);
                Phase0SLoadChainHost.TryRecordPrimaryError(
                    context.EvidencePath,
                    context.PackageId,
                    stage,
                    stage == "RUNTIME" ? "RUNTIME_FAILED" : "APPEND_FAILED",
                    exception);
            }
        }

        private static void DrawSetupPostfix(List<GameInterfaceLayer> ____gameInterfaceLayers)
        {
            if (postfixContext?.RuntimeFailed == true) return;
            try
            {
                InsertBiomeLayer(____gameInterfaceLayers);
            }
            catch (Exception exception)
            {
                DisableBiomeFeature("BIOME_LAYER", exception);
            }
            EnsureF5Layers(____gameInterfaceLayers);
            EnsureEntityLayer(____gameInterfaceLayers, true);
        }

        private static void EnsureEntityLayer(List<GameInterfaceLayer> layers, bool setupComplete)
        {
            var context = postfixContext;
            if (context == null || !(context.PackageId.StartsWith("entity-labels-", StringComparison.Ordinal) || context.PackageId.StartsWith("world-targets-", StringComparison.Ordinal) || context.PackageId.StartsWith("world-object-text-", StringComparison.Ordinal) || context.PackageId.StartsWith("information-summary-", StringComparison.Ordinal) || context.PackageId.StartsWith("direction-equipment-", StringComparison.Ordinal) || context.PackageId.StartsWith("death-history-", StringComparison.Ordinal) || context.PackageId.StartsWith("map-markers-exploration-", StringComparison.Ordinal) || (context.PackageId.StartsWith("footprints-", StringComparison.Ordinal) || (context.PackageId.StartsWith("item-browser-", StringComparison.Ordinal) || (context.PackageId.StartsWith("favorite-quick-items-", StringComparison.Ordinal) || (context.PackageId.StartsWith("coin-deposit-", StringComparison.Ordinal) || (context.PackageId.StartsWith("about-help-feedback-", StringComparison.Ordinal) || (context.PackageId.StartsWith("recovery-buffs-services-", StringComparison.Ordinal) || context.PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal))))))))) return;
            try
            {
                // Capture's early return precedes this Game-scale layer. Normal
                // menus and F5 follow it; neither UI scale nor drawToScreen is a
                // world-label visibility predicate. A missing anchor stays local.
                if (layers == null) throw new InvalidOperationException("Missing interface layers.");
                InsertF5Layer(layers, "JueMingR: Entity Labels", "Vanilla: Ingame Options", DrawEntityLabels, InterfaceScaleType.Game);
                entityLayerStatus = Rendering.WorldLayerStatus.Ready;
            }
            catch (Exception error)
            {
                // First Update can arrive before native SetupDrawInterfaceLayers.
                // Its catch-up attempt is not proof that drawing is broken. Only
                // a completed native setup can turn Pending into Unavailable.
                if (setupComplete)
                {
                    entityLayerStatus = Rendering.WorldLayerStatus.Unavailable;
                    context.Report.Report("world-labels", "install", error, "layer-unavailable");
                }
            }
            if (context.Labels != null) context.Labels.LayerStatus = entityLayerStatus;
            if (context.WorldTargets != null) context.WorldTargets.LayerStatus = entityLayerStatus;
            if (context.WorldObjects != null) context.WorldObjects.LayerStatus = entityLayerStatus;
            if (context.Guidance != null) context.Guidance.LayerStatus = entityLayerStatus;
            if(context.CombatObservation!=null)context.CombatObservation.LayerStatus=entityLayerStatus;
        }

        private static bool DrawEntityLabels()
        {
            // Returning false would stop all later native interface layers.
            if (postfixContext?.RuntimeFailed == true) return true;
            postfixContext?.DrawWorldLayers();
            return true;
        }

        private static void EnsureF5Layers(List<GameInterfaceLayer> layers)
        {
            // The first Update can precede native layer setup. An empty list at
            // that point is pending, not a failure. Never leave half a pointer
            // transaction when one of the other anchors is missing or ambiguous.
            var context = postfixContext;
            try
            {
                if (layers == null) throw new InvalidOperationException("Missing interface layers.");
                ValidateLayer(layers, "JueMingR: F5 Pointer Begin", "Vanilla: Achievement Complete Popups");
                ValidateLayer(layers, "JueMingR: F5 Window", "Vanilla: Cursor");
                ValidateLayer(layers, "JueMingR: F5 Hover Gate", "Vanilla: Mouse Over");
                ValidateLayer(layers, "JueMingR: F5 Pointer End", "Vanilla: Interface Logic 4");
                InsertF5Layer(layers, "JueMingR: F5 Pointer Begin", "Vanilla: Achievement Complete Popups", F5PointerBegin);
                InsertF5Layer(layers, "JueMingR: F5 Window", "Vanilla: Cursor", F5Window);
                InsertF5Layer(layers, "JueMingR: F5 Hover Gate", "Vanilla: Mouse Over", F5HoverGate);
                InsertF5Layer(layers, "JueMingR: F5 Pointer End", "Vanilla: Interface Logic 4", F5PointerEnd);
                f5LayersReady = true;
                if (context != null) context.PendingLayerFailure = null;
                if (context?.Shell != null) context.Shell.LayersReady = true;
            }
            catch (Exception error)
            {
                f5LayersReady = false;
                if (context?.Shell != null)
                {
                    context.Shell.LayersReady = false;
                    context.Shell.FailClosed("install-layers", error);
                }
                else if (context != null)
                {
                    context.PendingLayerFailure = error;
                    context.Report.Report("interface", "install-layers", error, "layers-unavailable");
                }
            }
        }

        private static void InsertF5Layer(List<GameInterfaceLayer> layers, string name, string anchor, GameInterfaceDrawMethod draw, InterfaceScaleType scale = InterfaceScaleType.UI)
        {
            int index = ValidateLayer(layers, name, anchor);
            if (index >= 0) layers.Insert(index, new LegacyGameInterfaceLayer(name, draw, scale));
        }

        private static int ValidateLayer(List<GameInterfaceLayer> layers, string name, string anchor)
        {
            int anchorIndex = -1, ownIndex = -1, anchors = 0, own = 0;
            for (int i = 0; i < layers.Count; i++)
            {
                if (layers[i] == null) continue;
                if (layers[i].Name == anchor) { anchorIndex = i; anchors++; }
                if (layers[i].Name == name) { ownIndex = i; own++; }
            }
            // Names alone are insufficient: pointer gates depend on these exact neighboring layers.
            if (anchors != 1 || own > 1 || (own == 1 && ownIndex + 1 != anchorIndex))
                throw new InvalidOperationException("F5 interface layer anchor is unavailable or ambiguous.");
            return own == 0 ? anchorIndex : -1;
        }

        private static bool F5PointerBegin() { return postfixContext == null || postfixContext.RuntimeFailed || postfixContext.Shell == null || postfixContext.Shell.BeginPointerLayer(); }
        private static bool F5Window() { if (postfixContext?.RuntimeFailed == true) return true; postfixContext?.DrawToolbar(); return postfixContext == null || postfixContext.Shell == null || postfixContext.Shell.DrawLayer(); }
        private static bool F5HoverGate() { return postfixContext == null || postfixContext.RuntimeFailed || postfixContext.Shell == null || postfixContext.Shell.HoverGateLayer(); }
        private static bool F5PointerEnd() { return postfixContext == null || postfixContext.Shell == null || postfixContext.Shell.EndPointerLayer(); }

        private static void InsertBiomeLayer(List<GameInterfaceLayer> layers)
        {
            if (layers == null)
            {
                throw new InvalidOperationException("The Terraria interface layer list is unavailable.");
            }

            int anchorIndex = -1;
            int anchorCount = 0;
            int ownLayerCount = 0;
            for (int index = 0; index < layers.Count; index++)
            {
                GameInterfaceLayer layer = layers[index];
                string name = layer == null ? string.Empty : layer.Name;
                if (String.Equals(name, BiomeLayerAnchorName, StringComparison.Ordinal))
                {
                    anchorIndex = index;
                    anchorCount++;
                }
                if (String.Equals(name, BiomeLayerName, StringComparison.Ordinal))
                {
                    ownLayerCount++;
                }
            }

            if (anchorCount != 1 || ownLayerCount != 0)
            {
                throw new InvalidOperationException("The fixed Phase 0-T interface layer anchor is missing or ambiguous.");
            }

            layers.Insert(
                anchorIndex,
                new LegacyGameInterfaceLayer(
                    BiomeLayerName,
                    DrawBiomeDisplayLayer,
                    InterfaceScaleType.UI));
        }

        private static void EnsureBiomeLayerForHandoff(List<GameInterfaceLayer> layers)
        {
            if (layers == null)
            {
                // SetupDrawInterfaceLayers has not run yet; its exact postfix
                // remains the sole insertion path when setup happens later.
                return;
            }

            int anchorIndex = -1;
            int anchorCount = 0;
            int ownLayerIndex = -1;
            int ownLayerCount = 0;
            for (int index = 0; index < layers.Count; index++)
            {
                GameInterfaceLayer layer = layers[index];
                string name = layer == null ? string.Empty : layer.Name;
                if (String.Equals(name, BiomeLayerAnchorName, StringComparison.Ordinal))
                {
                    anchorIndex = index;
                    anchorCount++;
                }
                if (String.Equals(name, BiomeLayerName, StringComparison.Ordinal))
                {
                    ownLayerIndex = index;
                    ownLayerCount++;
                }
            }

            if (ownLayerCount == 1 &&
                anchorCount == 1 &&
                ownLayerIndex + 1 == anchorIndex)
            {
                return;
            }
            if (ownLayerCount != 0)
            {
                throw new InvalidOperationException(
                    "The Phase 0-T interface layer is duplicated or misplaced.");
            }

            InsertBiomeLayer(layers);
        }

        private static bool DrawBiomeDisplayLayer()
        {
            // One shared consumer replaces the former fixed-position biome
            // drawing. All native observation and layout finish before Draw.
            if (postfixContext?.RuntimeFailed == true) return true;
            postfixContext?.DrawInformation();
            return true;
        }

        private static void DisableBiomeFeature(string stage, Exception exception)
        {
            Interlocked.Exchange(ref biomeFeatureFailed, 1);
            PostfixContext context = postfixContext;
            if (context != null)
            {
                // A display-only failure cannot invalidate the shared Session
                // or another feature's operations and in-flight ownership.
                context.Runtime?.FailClosed();
                context.RecordBiomeFailure(stage, exception);
            }
        }

        private static void CompleteEmptyHandoffOnce()
        {
            if (Interlocked.CompareExchange(ref handoffGate, 1, 0) != 0)
            {
                throw new InvalidOperationException("The Phase 0-S empty handoff was already consumed.");
            }
        }

        private sealed partial class PostfixContext
        {
            internal readonly Input.HostInputState Input = new Input.HostInputState();
            private Phase0TBiomeRuntime runtime;
#if JMR_INPUT_DIAGNOSTIC
            // A settled Runtime Session plus the native gameplay gate excludes
            // menu/loading edges; gameMenu=false alone is not a late-window arm.
            internal bool DiagnosticGameplayActive {get{return runtime!=null && runtime.SharedRuntime.IsSessionActive && !Terraria.Main.gameMenu && Terraria.Main.CanUpdateGameplay;}}
#endif
            private ulong updateTick;
            private readonly string gameDirectory;
            private readonly string predictionHostHash;
            private readonly bool exactPredictionComparison;
            private HostPreferences preferences;
            private Notes.HostNotes notes;
            private Onboarding.HostOnboarding onboarding;
            private Items.HostItems items;
            private bool startupEvidenceComplete;
            private bool compositionFailed, failureResourcesRetired;
            internal bool RuntimeFailed { get { return compositionFailed || runtime != null && runtime.SharedRuntime.HasFailed; } }
            internal Exception RuntimeCleanupFailure { get; private set; }
            private string pendingBiomeErrorStage;
            private Exception pendingBiomeError;

            internal PostfixContext(string packageId, string evidencePath, string gameDirectory)
                :this(packageId,evidencePath,gameDirectory,null){}
            internal PostfixContext(string packageId, string evidencePath, string gameDirectory,string predictionHostHash)
                :this(packageId,evidencePath,gameDirectory,predictionHostHash,false){}
            internal PostfixContext(string packageId, string evidencePath, string gameDirectory,string predictionHostHash,bool exactPredictionComparison)
            {
                Report = new F5FailureReport(gameDirectory);
                Input.Report = (phase, error) => Report.Report("input", phase, error, phase == "focus" ? "unfocused" : "await-neutral");
                PackageId = packageId;
                EvidencePath = evidencePath;
                this.gameDirectory = gameDirectory;
                this.predictionHostHash=predictionHostHash;
                this.exactPredictionComparison=exactPredictionComparison;
            }

            internal string PackageId { get; private set; }

            internal string EvidencePath { get; private set; }

            internal Phase0TBiomeRuntime Runtime
            {
                get { return runtime; }
            }

            internal F5Shell Shell { get; private set; }
            internal EntityLabels.HostEntityLabels Labels { get; private set; }
            internal WorldTargets.HostWorldTargets WorldTargets { get; private set; }
            internal WorldObjectText.HostWorldObjectText WorldObjects { get; private set; }
            internal Information.HostInformation Information { get; private set; }
            internal WeaponStats.HostWeaponStats WeaponStats { get; private set; }
            internal Guidance.HostGuidance Guidance { get; private set; }
            private readonly Features.HiddenFeatures.HiddenFeatureAccess hiddenAccess = new Features.HiddenFeatures.HiddenFeatureAccess();
            internal DeathHistory.HostDeathRecords DeathRecords { get; private set; }
            internal Map.HostMapFeatures MapFeatures { get; private set; }
            internal Footprints.HostFootprints Footprints { get; private set; }
            internal ItemBrowser.HostItemBrowser Browser { get; private set; }
            internal QuickItems.HostQuickItems QuickItems { get; private set; }
            internal KeepFavorited.HostKeepFavorited KeepFavorited { get; private set; }
            internal CoinDeposit.HostCoinDeposit CoinDeposit { get; private set; }
            internal Recovery.HostRecovery Recovery { get; private set; }
            internal Processing.HostProcessing Processing { get; private set; }
            internal Blueprint.HostBlueprint Blueprint { get; private set; }
            internal Tools.HostTools Tools {get;private set;}
            internal Fishing.HostFishing Fishing {get;private set;}
            internal Journey.JourneySession Journey { get; private set; }
            internal View.HostView View { get; private set; }
            internal Movement.MovementSession Movement { get; private set; }
            internal Combat.HostCombat Combat {get;private set;}
            internal AfkMode.HostAfkMode Afk {get;private set;}
            internal Instruments.HostInstrumentGuide Guide {get;private set;}
            internal Instruments.HostInstrumentLibrary InstrumentLibrary {get;private set;}
            internal Companions.HostCompanions Companions {get;private set;}
            internal Combat.HostCombatObservation CombatObservation {get;private set;}
            internal Combat.HostCombatExperiments CombatExperiments {get;private set;}
            internal Feedback.LocalShortFeedback ShortFeedback { get; private set; }
            private Hotkeys.HotkeyStateFeedback hotkeyFeedback;
            private Npcs.NativeNpcObservation nativeNpcs;
            internal readonly Information.InformationReadiness InformationReadiness = new Information.InformationReadiness();
            private Information.InformationSourceHooks informationHooks;
            private WorldGenPreview.WorldGenPreviewHooks worldGenPreview;
            internal void InstallWorldGenPreview(Assembly target)
            {
                worldGenPreview = new WorldGenPreview.WorldGenPreviewHooks(Input, error => RecordBiomeFailure("WORLDGEN_PREVIEW", error));
                worldGenPreview.Install(target);
            }
            internal void DisposeWorldGenPreview() { worldGenPreview?.Dispose(); }
            internal void ProcessWorldGenPreviewInput() { if (!RuntimeFailed) worldGenPreview?.ProcessInput(); }
            internal void InstallInformationSources()
            {
                if (!(PackageId.StartsWith("information-summary-", StringComparison.Ordinal) || PackageId.StartsWith("direction-equipment-", StringComparison.Ordinal) || PackageId.StartsWith("death-history-", StringComparison.Ordinal) || PackageId.StartsWith("map-markers-exploration-", StringComparison.Ordinal) || (PackageId.StartsWith("footprints-", StringComparison.Ordinal) || PackageId.StartsWith("item-browser-", StringComparison.Ordinal) || (PackageId.StartsWith("favorite-quick-items-", StringComparison.Ordinal) || (PackageId.StartsWith("coin-deposit-", StringComparison.Ordinal) || (PackageId.StartsWith("about-help-feedback-", StringComparison.Ordinal) || (PackageId.StartsWith("recovery-buffs-services-", StringComparison.Ordinal) || PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal))))))) || informationHooks != null) return;
                informationHooks = new Information.InformationSourceHooks(InformationReadiness); informationHooks.Install();
            }
            internal void DisposeInformationSources() { informationHooks?.Dispose(); }
            private World.WorldTileObservation worldTiles;

            internal void RecordBiomeFailure(string stage, Exception exception)
            {
                // A local layer can fail before the first Update handoff. Keep
                // only its first cause until events 01..05 commit; inserting an
                // ERROR into that prefix would prevent healthy features starting.
                if (!startupEvidenceComplete)
                {
                    if (pendingBiomeError == null) { pendingBiomeErrorStage = stage; pendingBiomeError = exception; }
                    return;
                }
                Report.Report("host", stage, exception, "local-failure");
                Phase0SLoadChainHost.TryRecordPrimaryError(EvidencePath, PackageId, stage, "FEATURE_FAILED", exception);
            }

            internal void CompleteStartupEvidence()
            {
                startupEvidenceComplete = true;
                Exception error = pendingBiomeError;
                string stage = pendingBiomeErrorStage;
                pendingBiomeError = null; pendingBiomeErrorStage = null;
                if (error != null) RecordBiomeFailure(stage, error);
            }

            internal void InitializeRuntime(bool enabled)
            {
                if (compositionFailed) return;
                if (runtime != null)
                {
                    throw new InvalidOperationException("The Phase 0-T runtime was already initialized.");
                }

                using (var hooks = new StartupHooks()) ComposeFeatures(enabled, hooks);
            }

            private void ComposeFeatures(bool enabled, StartupHooks hooks)
            {
                preferences = new HostPreferences(gameDirectory);
#if JMR_BLUEPRINT_DIAGNOSTIC
                JueMingR.TerrariaHost.Blueprint.BlueprintBuildTrace.Initialize(gameDirectory,PackageId,Terraria.Main.versionNumber);
#endif
                bool quickPackage = (PackageId.StartsWith("favorite-quick-items-", StringComparison.Ordinal) || (PackageId.StartsWith("coin-deposit-", StringComparison.Ordinal) || (PackageId.StartsWith("about-help-feedback-", StringComparison.Ordinal) || (PackageId.StartsWith("recovery-buffs-services-", StringComparison.Ordinal) || PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal)))));
                bool footprintPackage = (PackageId.StartsWith("footprints-", StringComparison.Ordinal) || PackageId.StartsWith("item-browser-", StringComparison.Ordinal) || quickPackage);
                bool mapPackage = footprintPackage || PackageId.StartsWith("map-markers-exploration-", StringComparison.Ordinal);
                bool deathPackage = mapPackage || PackageId.StartsWith("death-history-", StringComparison.Ordinal);
                bool guidancePackage = deathPackage || PackageId.StartsWith("direction-equipment-", StringComparison.Ordinal);
                bool informationPackage = guidancePackage || PackageId.StartsWith("information-summary-", StringComparison.Ordinal);
                bool objectPackage = informationPackage || PackageId.StartsWith("world-object-text-", StringComparison.Ordinal);
                bool worldPackage = objectPackage || PackageId.StartsWith("world-targets-", StringComparison.Ordinal);
                bool entityPackage = worldPackage || PackageId.StartsWith("entity-labels-", StringComparison.Ordinal);
                bool hotkeyPackage = entityPackage || PackageId.StartsWith("unified-hotkeys-", StringComparison.Ordinal);
                bool itemPackage = hotkeyPackage || PackageId.StartsWith("item-automation-", StringComparison.Ordinal);
                var itemProbe = itemPackage ? new Items.ItemSessionProbe() : null;
                runtime = itemPackage ? Phase0TBiomeRuntime.Create(enabled, preferences.BiomeLoaded && preferences.BiomeEnabled, itemProbe) :
                    Phase0TBiomeRuntime.Create(enabled, preferences.BiomeLoaded && preferences.BiomeEnabled);
                runtime.SharedRuntime.FailureReporter = ReportFeatureFailure;
                if (itemPackage)
                {
                    items = new Items.HostItems(gameDirectory, runtime.SharedRuntime,
                        () => Input.CanRunAutomaticActions && (Shell == null || Shell.CanStartJourneyItemOperation), () => Input.CanStartActions);
                    if (quickPackage)
                    {
                        QuickItems = new QuickItems.HostQuickItems(gameDirectory,runtime.SharedRuntime,items,Input);
                        KeepFavorited = new KeepFavorited.HostKeepFavorited(QuickItems);
                        runtime.SharedRuntime.AddFeature(KeepFavorited);
                        runtime.SharedRuntime.AddFeature(new ChestFavorites.HostChestFavorites(gameDirectory, Input));
                    }
                    if(PackageId.StartsWith("continuous-processing-",StringComparison.Ordinal))
                    {Processing=new Processing.HostProcessing(gameDirectory,runtime.SharedRuntime,items,Input);runtime.SharedRuntime.AddFeature(Processing);}
                    runtime.SharedRuntime.AddFeature(items);
                    if (QuickItems != null) runtime.SharedRuntime.AddFeature(QuickItems);
                    if ((PackageId.StartsWith("coin-deposit-", StringComparison.Ordinal) || (PackageId.StartsWith("about-help-feedback-", StringComparison.Ordinal) || (PackageId.StartsWith("recovery-buffs-services-", StringComparison.Ordinal) || PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal)))))
                    {
                        CoinDeposit = new CoinDeposit.HostCoinDeposit(gameDirectory, runtime.SharedRuntime, items, Input);
                        runtime.SharedRuntime.AddFeature(CoinDeposit);
                    }
                }
                nativeNpcs = new Npcs.NativeNpcObservation();
                // Model services and pages are paused for every payload identity.
                // Ordinary companions keep their own tools, archive and runtime.
                if(PackageId.StartsWith("continuous-processing-",StringComparison.Ordinal))
                {
                    Tools=new Tools.HostTools(gameDirectory,runtime.SharedRuntime,items,Input,nativeNpcs);runtime.SharedRuntime.AddFeature(Tools);
                    Fishing=new Fishing.HostFishing(gameDirectory,Tools,KeepFavorited);runtime.SharedRuntime.AddFeature(Fishing);
                    Combat=new Combat.HostCombat(gameDirectory,Tools);runtime.SharedRuntime.AddFeature(Combat);
                    Combat.Handoff.Attach(Processing,QuickItems);
                    Afk=new AfkMode.HostAfkMode(gameDirectory,Tools);Afk.Attach(QuickItems,Processing);runtime.SharedRuntime.AddFeature(Afk);
                    Guide = new Instruments.HostInstrumentGuide(gameDirectory, Tools);
                    runtime.SharedRuntime.AddFeature(Guide);
                    Instruments.InstrumentHooks.Install(Guide, Tools);
                    InstrumentLibrary = new Instruments.HostInstrumentLibrary(gameDirectory, Tools);
                    runtime.SharedRuntime.AddFeature(InstrumentLibrary);
                    var worldMemory = new World.WorldMemory(gameDirectory);
                    runtime.SharedRuntime.AddFeature(worldMemory);
                    Companions = new Companions.HostCompanions(gameDirectory, modelChatAvailable: false)
                    {
                        OwnerOperations = items.Ownership,
                        OwnerItems = items,
                        SharedWorldMemory = worldMemory,
                        OpenDeletedChatStore = () => new Infrastructure.Llm.LlmFileStore(gameDirectory)
                    };
                    Companions.HeldServiceSlot = (context,slot,right) =>
                        (context != 5 || Processing.Available) && Companions.ManualServiceSlot(context,slot,right);
                    if (Processing.Available) Processing.Reforge.Companions = Companions;
                    runtime.SharedRuntime.AddFeature(Companions);
                    var humanFishingBackground = Tools.FishingBackgroundDemand;
                    Tools.FishingBackgroundDemand = () => humanFishingBackground?.Invoke() == true || Companions.WantsFishingBackground;
                    CombatObservation=new Combat.HostCombatObservation(gameDirectory,runtime.SharedRuntime,Input,nativeNpcs,predictionHostHash==null?null:new Combat.Prediction.PredictionLaunchIdentity(predictionHostHash,gameDirectory),PackageId,exactPredictionComparison){LayerStatus=entityLayerStatus};runtime.SharedRuntime.AddFeature(CombatObservation);
                    Combat.Attack=CombatObservation.Attack=new Combat.HostAttackAim(Combat,CombatObservation);
                    CombatExperiments=new Combat.HostCombatExperiments(gameDirectory,Combat,CombatObservation,hiddenAccess);
                    runtime.SharedRuntime.AddFeature(CombatExperiments);CombatExperiments.Install();
                }
                if (entityPackage) { Labels = new EntityLabels.HostEntityLabels(gameDirectory, runtime.SharedRuntime, nativeNpcs) { LayerStatus = entityLayerStatus }; runtime.SharedRuntime.AddFeature(Labels); }
                if (worldPackage) { worldTiles = new World.WorldTileObservation(() => runtime.SharedRuntime.IsSessionActive); WorldTargets = new WorldTargets.HostWorldTargets(gameDirectory, runtime.SharedRuntime, worldTiles) { LayerStatus = entityLayerStatus }; runtime.SharedRuntime.AddFeature(WorldTargets); }
                if((PackageId.StartsWith("recovery-buffs-services-",StringComparison.Ordinal) || PackageId.StartsWith("continuous-processing-",StringComparison.Ordinal)))
                {Recovery=new Recovery.HostRecovery(gameDirectory,runtime.SharedRuntime,items,Input,worldTiles,nativeNpcs);runtime.SharedRuntime.AddFeature(Recovery);}
                if (objectPackage) { WorldObjects = new WorldObjectText.HostWorldObjectText(gameDirectory, runtime.SharedRuntime, worldTiles, () => items != null && items.World.AutomaticOperation || Blueprint?.AutomaticContainerOperation == true) { LayerStatus = entityLayerStatus }; runtime.SharedRuntime.AddFeature(WorldObjects); }
                Information = new Information.HostInformation(gameDirectory, runtime, preferences, InformationReadiness, nativeNpcs);
                runtime.SharedRuntime.AddFeature(Information);
                WeaponStats = new WeaponStats.HostWeaponStats(gameDirectory);
                runtime.SharedRuntime.AddFeature(WeaponStats);
                Fishing?.AttachInformation(Information);
                if (guidancePackage) { Guidance = new Guidance.HostGuidance(gameDirectory, runtime.SharedRuntime, nativeNpcs, () => Input.CanStartActions, () => Shell != null && Shell.CanExecuteMerchantInput, () => Input.CanPrepareText, hiddenAccess) { LayerStatus = entityLayerStatus }; runtime.SharedRuntime.AddFeature(Guidance); }
                if (deathPackage) { DeathRecords = new DeathHistory.HostDeathRecords(gameDirectory, runtime.SharedRuntime, itemProbe); runtime.SharedRuntime.AddFeature(DeathRecords); }
                if (mapPackage) { MapFeatures = new Map.HostMapFeatures(gameDirectory, runtime.SharedRuntime, itemProbe, Input); runtime.SharedRuntime.AddFeature(MapFeatures); }
                if (footprintPackage) { Footprints = new Footprints.HostFootprints(gameDirectory, runtime.SharedRuntime, itemProbe, Input); runtime.SharedRuntime.AddFeature(Footprints); }
                MapFeatures?.LandmarkLayer.Attach(Footprints?.Layer, () => Shell.BlocksMapInput || MapFeatures.Layer.OwnsPointer);
                notes = new Notes.HostNotes(gameDirectory);
                if (PackageId.StartsWith("item-browser-", StringComparison.Ordinal) || quickPackage) Browser = new ItemBrowser.HostItemBrowser(gameDirectory, worldTiles, Input);
                if (Guidance != null && Browser != null) Guidance.World.BrowserPicking = () => Browser.Targets.Picking;
                if (Companions != null)
                {
                    Companions.ChatKnowledge = Browser?.Knowledge;
                    Companions.TaskSelectedMarker = () => MapFeatures?.TaskSelectedMarker;
                    Companions.TaskBlueprint = () => Blueprint;
                    Companions.TaskMarkers = () =>
                    {
                        var map = MapFeatures;
                        var saved = map?.Markers.Saved;
                        return map != null && map.OwnershipCurrent && map.Markers.Loaded && saved?.Pair == map.Pair
                            ? saved?.Records ?? Array.Empty<JueMingR.Features.MapMarkers.MarkerRecord>()
                            : Array.Empty<JueMingR.Features.MapMarkers.MarkerRecord>();
                    };
                }
                if (hotkeyPackage) ShortFeedback = new Feedback.LocalShortFeedback(runtime.SharedRuntime, Input);
                if (Companions != null && ShortFeedback != null)
                    Companions.ManualRecallFeedback = (id, text, succeeded) =>
                        ShortFeedback.Show("companions.wormhole." + id.ToString("N"), text, succeeded, () => true, ShortFeedback.Capture());
                if (PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal))
                {
                    Journey = new Journey.JourneySession(runtime.SharedRuntime, hiddenAccess, () => Input.CanPrepareText);
                    runtime.SharedRuntime.AddFeature(Journey);
                    Movement = new Movement.MovementSession(gameDirectory, runtime.SharedRuntime, Input, items, Fishing?.Equipment);
                    Movement.FallHost.AttachTools(Tools);
                    runtime.SharedRuntime.AddFeature(Movement);
                    var blueprintLibrary = new Features.Blueprint.LibraryState(new Infrastructure.Blueprint.FileBlueprintLibrary(System.IO.Path.Combine(gameDirectory, "JueMingRData", "blueprints", "templates")));
                    Blueprint = new Blueprint.HostBlueprint(gameDirectory, runtime.SharedRuntime, Input, worldTiles, blueprintLibrary);
                    Blueprint.AttachBuildTools(Tools);
                    if (Browser != null) Blueprint.AttachMaterialKnowledge(Browser.Knowledge, (slot, item) => Tools != null && Tools.BuildInventoryEligible(slot, item));
                    runtime.SharedRuntime.AddFeature(Blueprint);
                    View = new View.HostView(gameDirectory, runtime.SharedRuntime, Input);
                    runtime.SharedRuntime.AddFeature(View);
                }
                // All owners and small callees are now known. Finish before
                // binding UI/report consumers or publishing the runtime handoff.
                hooks.Commit();
                if (Tools != null && Tools.SetupError == null && JueMingR.TerrariaHost.Tools.ToolHooks.FoxsparksSetupError is Exception foxsparksError)
                    RecordBiomeFailure("COMBAT_FOXSPARKS_ABI", foxsparksError);
                var hotkeys = hotkeyPackage ? new Hotkeys.HostHotkeys(gameDirectory, runtime, preferences, items, Labels, WorldTargets, WorldObjects,
                    informationPackage ? Information : null, () => Shell != null && Shell.CanAdjustInformation, () => Shell?.RequestInformationAdjustment(), Guidance, DeathRecords, MapFeatures, Footprints, Browser == null ? (Func<bool>)null : Browser.CanAnnounce, Browser == null ? (Action<HotkeyChord>)null : Browser.Announce, Browser?.Announcements, QuickItems, CoinDeposit, Recovery, Processing, ShortFeedback, Tools, Fishing, Combat, CombatObservation, Journey, hiddenAccess, () => Shell?.ToggleJourneyFromHotkey(), Movement, Blueprint, View, CombatExperiments, Afk, Companions == null ? (Func<bool>)null : () => Shell != null && Shell.CanToggleCompanionsFromHotkey, Companions == null ? (Action<HotkeyChord>)null : chord => Shell?.ToggleCompanionsFromHotkey(chord),
                    instrumentGuide: Guide, browser: Browser, library: InstrumentLibrary,
                    openLibrary: chord => Shell?.OpenInstrumentLibraryFromHotkey(chord), weaponStats: WeaponStats) : null;
                hotkeyFeedback = hotkeys?.Feedback;
                Shell = new F5Shell(runtime, preferences, notes, items, Input, hotkeys, Labels, WorldTargets, WorldObjects, Information, Guidance, DeathRecords, MapFeatures, Footprints, Browser?.Announcements, hiddenAccess, showCompanionAiPages: false)
                { LayersReady = f5LayersReady, FailureReport = Report };
                if (WeaponStats != null) Shell.AttachWeaponStats(WeaponStats);
                if (Blueprint != null) { Blueprint.Shell = Shell; Shell.AttachBlueprint(Blueprint); }
                if (Journey != null) Shell.AttachJourney(Journey);
                if (View != null) Shell.AttachView(View);
                if (Afk != null) Shell.AttachAfk(Afk);
                if (Guide != null) Shell.AttachInstrumentGuide(Guide);
                if (InstrumentLibrary != null) Shell.AttachInstrumentLibrary(InstrumentLibrary);
                Shell.Companions=Companions;
                if (Movement != null) { Shell.AttachMovement(Movement); Movement.CanMovementInput = () => Shell.CanMovementInput; Movement.CanTeleportPointer = () => Shell.CanMovementInput && !Shell.OwnsPointer && !Terraria.Main.LocalPlayer.mouseInterface; }
                if (Browser != null && MapFeatures != null)
                {
                    Browser.CanSearchMap = MapFeatures.Search.CanFind;
                    Browser.SearchMap = MapFeatures.Search.FromItem;
                    MapFeatures.Search.CloseBrowser = Shell.CloseForMapLocate;
                }
                if (WeaponStats != null && MapFeatures != null)
                {
                    WeaponStats.CanSearchMap = MapFeatures.Search.CanFind;
                    WeaponStats.SearchMap = MapFeatures.Search.FromItem;
                    WeaponStats.MapWorldHintsOverlay.ExternalMapPanelBounds = () =>
                        MapFeatures.Search.Showing ? MapFeatures.Search.Layer.Panel.Bounds : default(F5.F5Rect);
                    WeaponStats.MapWorldHintsOverlay.ExternalMapOwnsPointer = () => Input.MapPointerOwned;
                    WeaponStats.MapWorldHintsOverlay.SubmitMapSearch = query => MapFeatures.Search.SearchFromPin(query);
                }
                if (WeaponStats != null && Blueprint != null)
                {
                    WeaponStats.TryBeginPixelArtSave = (string bpName, Features.Blueprint.CaptureCell[] cells, int w, int h, out string err) =>
                        Blueprint.TryBeginPixelArtSave(bpName, cells, w, h, out err);
                    WeaponStats.GetPixelArtSaveState = (out bool busy, out bool succeeded, out string msg) =>
                    {
                        busy = Blueprint.PixelArtSaveBusy;
                        succeeded = Blueprint.PixelArtSaveSucceeded;
                        msg = Blueprint.PixelArtSaveMessage;
                    };
                    WeaponStats.OpenSavedPixelArtInLibrary = () => Blueprint.TryOpenSavedPixelArtInLibrary();
                    WeaponStats.GetGameWindowHandle = () => Input.CaptureGameWindow();
                }
                Browser?.Attach(Shell, hotkeys);
                if(Tools!=null){Shell.AttachTools(Tools);Tools.CanInterface=()=>Shell.CanAutomaticProcessingInput;Tools.CanCaptureInterface=()=>Shell.CanCaptureInput;Tools.CanInventoryPreparationInterface=()=>Shell.CanInventoryPreparationInput;Tools.CanMouseInterface=()=>Shell.CanAutomaticMouseInterface;Tools.Feedback=ShortFeedback;}
                if(Combat!=null){Shell.AttachCombat(Combat);
                    if (WeaponStats != null)
                    {
                        WeaponStats.GetUnifiedWhipEnabled = () => Combat.IsEnabled(Features.Combat.CombatOptions.WhipAutoSwitchFeature);
                        WeaponStats.SetUnifiedWhipEnabled = whipEnabled => Combat.Set(Features.Combat.CombatOptions.WhipAutoSwitchFeature, whipEnabled);
                        Combat.WhipSwitch.ProfileProvider = () => new Combat.WhipSwitchProfile
                        {
                            UseCustomList = WeaponStats.WhipSmartUseCustomList,
                            RefreshFrames = WeaponStats.WhipSmartRefreshFrames,
                            RetryCooldownFrames = WeaponStats.WhipSmartRetryCooldownFrames,
                            SingleSlotSpeedBuff = WeaponStats.WhipSmartSingleSlotSpeedBuff,
                            SkipSpeedWhipWhileBuffActive = WeaponStats.WhipSmartSkipSpeedWhipWhileBuffActive,
                            ReturnToFirst = WeaponStats.WhipReturnToFirst,
                            CycleSpec = WeaponStats.WhipCycle
                        };
                    }
#if JMR_AIM_LIGHT
                    Combat.CanInterface=Shell.PrismCombatInterface;
#else
                    Combat.CanInterface=()=>Shell.CanTargetInput && !Shell.OwnsPointer && Shell.CanAutomaticMouseInterface;
#endif
                }
                if(CombatObservation!=null)Shell.AttachCombatObservation(CombatObservation);
                if(CombatExperiments!=null)Shell.AttachCombatExperiments(CombatExperiments);
                if(Fishing!=null)Shell.AttachFishing(Fishing);
                if(Processing!=null){Shell.AttachProcessing(Processing);Processing.CanInterface=()=>Shell.CanProcessingInput;Processing.CanAutomaticInterface=()=>Shell.CanAutomaticProcessingInput;Processing.BankGuardsReady=()=>Recovery!=null && Recovery.Available;}
                if(Recovery!=null){Shell.AttachRecovery(Recovery);Recovery.CanGameplay=()=>Shell.CanAutomaticTargetInput && !Terraria.Main.mapFullscreen;Recovery.CanMouseInterface=()=>Shell.CanAutomaticMouseInterface;Recovery.CanBuffInterface=()=>Shell.CanAutomaticBuff;Recovery.IsQuickUse=()=>QuickItems!=null && (QuickItems.Use.Active || QuickItems.Use.InNativeUse);}
                if ((PackageId.StartsWith("about-help-feedback-", StringComparison.Ordinal) || (PackageId.StartsWith("recovery-buffs-services-", StringComparison.Ordinal) || PackageId.StartsWith("continuous-processing-", StringComparison.Ordinal))))
                { onboarding = new Onboarding.HostOnboarding(gameDirectory); runtime.SharedRuntime.AddFeature(onboarding); Shell.AttachOnboarding(onboarding); }
                if (ShortFeedback != null)
                {
                    runtime.SharedRuntime.AddFeature(ShortFeedback); Shell.ShortFeedback = ShortFeedback;
                    if (items != null) items.Operations.DiscardFeedback.Present = ShortFeedback.Discard;
                }
                if (CoinDeposit != null) { Shell.AttachCoinDeposit(CoinDeposit); CoinDeposit.CanGameplay = () => Shell.CanAutomaticTargetInput && !Terraria.Main.mapFullscreen; }
                if (QuickItems != null) { Shell.AttachQuickItems(QuickItems); QuickItems.CanGameplay=Shell.CanQuickInput; }
                if (MapFeatures != null) { MapFeatures.Layer.UiOwnsInput = () => Shell.BlocksMapInput || Input.MapPointerOwned; MapFeatures.Layer.CloseForLocate = Shell.CloseForMapLocate; }
                if (Footprints != null) Footprints.Layer.UiOwnsInput = () => Shell.BlocksMapInput || MapFeatures != null && MapFeatures.Layer.OwnsPointer;
                if (Blueprint != null)
                {
                    // The zone editor is modal, including the blank brush and
                    // release tails. Blueprint capture itself remains nonmodal.
                    var previousMapPointer = Input.ClaimsMapPointer;
                    Input.ClaimsMapPointer = () => Shell.ZonePointerOwned || (previousMapPointer?.Invoke() ?? false) || (!runtime.SharedRuntime.IsFeatureFailed(Blueprint) && Blueprint.Toolbar.HitCurrent());
                    var mapping = Input.BlueprintMapping;
                    Action<Blueprint.HostBlueprint> observe = _ => mapping?.Invoke();
                    Input.BlueprintMapping = () => FeatureCall(Blueprint, "mapping", observe);
                }
                MapFeatures?.Search.Layer.Attach(() => Shell.BlocksMapInput || MapFeatures.Layer.OwnsPointer);
                BindReports();
                if (PendingLayerFailure != null) Shell.FailClosed("install-layers", PendingLayerFailure);
            }

            internal void UpdateRuntime()
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                JueMingR.TerrariaHost.Blueprint.BlueprintBuildTraceHost.Outer(Blueprint,Input,updateTick);
#endif
                Phase0TBiomeRuntime current = runtime;
                if (current == null)
                {
                    return;
                }

                if (current.SharedRuntime.HasFailed)
                {
                    FailRuntimeClosed();
                    current.Update(updateTick); // Identity edges and finite returns only.
                    updateTick = unchecked(updateTick + 1);
                    return;
                }

                items?.DrainSourceFailure();
                PollOwners();
                worldTiles?.BeginTick();
                nativeNpcs?.BeginCompleted((long)Terraria.Main.GameUpdateCount);
                current.Update(updateTick);
                if (current.SharedRuntime.HasFailed)
                {
                    FailRuntimeClosed();
                    updateTick = unchecked(updateTick + 1);
                    return;
                }
                Browser?.BeginGeneration(current.SharedRuntime.Generation);
                Optional("browser", "update", c => c.Browser?.Update(unchecked((long)c.updateTick)), (c, e) => c.Browser?.Suspend());
                Optional("hotkey-feedback", "poll", c => c.hotkeyFeedback?.Poll(), (c, e) => c.hotkeyFeedback?.Clear());
                updateTick = unchecked(updateTick + 1);
            }

            internal void FailRuntimeClosed()
            {
                Phase0TBiomeRuntime current = runtime;
                if (current == null) compositionFailed = true;
                else current.SharedRuntime.FailClosed();
                if (failureResourcesRetired) return;
                failureResourcesRetired = true;
                pendingFailureNotice = "决明因运行异常已停止，未确认的操作不会自动重试。";
                // Runtime is the sole common terminal owner and covers every
                // registered feature (including Journey). These are composition
                // resources outside that feature list; one throwing cleanup
                // cannot skip the others or falsely report a complete return.
                AttemptFailureCleanup(() => Browser?.FailClosed());
                AttemptFailureCleanup(() => Shell?.FailClosed());
                AttemptFailureCleanup(() => hotkeyFeedback?.Clear());
                AttemptFailureCleanup(() => nativeNpcs?.Clear());
                AttemptFailureCleanup(DisposeInformationSources);
                AttemptFailureCleanup(DisposeWorldGenPreview);
            }

            private void AttemptFailureCleanup(Action cleanup)
            {
                try { cleanup(); }
                catch (Exception exception)
                {
                    if (RuntimeCleanupFailure == null) RuntimeCleanupFailure = exception;
                    Report.Report("runtime", "resource-cleanup", exception, "cleanup-incomplete");
                }
            }

            internal void ProcessNativeCompanionCreationInput()
            {
                // Main.UpdateUIStates precedes DoUpdate_HandleInput in .8.
                // Only our exact native creator defers that early dispatch;
                // flush it once after final sampling, before any world action.
                if (!RuntimeFailed) F5.CompanionCreationSession.FlushNativeUpdate(Shell);
            }

            internal void UpdateShell()
            {
                if (RuntimeFailed) { FailRuntimeClosed(); return; }
                try { Shell?.AfterUpdate(); }
                catch (Exception error) { Shell?.FailClosed("prepare", error); }
                PrepareDisplays();
            }
        }
    }

    internal sealed class RuntimeManifest
    {
        private static readonly string[] Keys =
        {
            "schemaVersion",
            "packageId",
            "sourceCommit",
            "targetAssemblySimpleName",
            "targetAssemblyVersion",
            "targetAssemblyMvid",
            "targetAssemblySha256",
            "reLogicAssemblySimpleName",
            "reLogicAssemblyVersion",
            "reLogicAssemblyPublicKeyToken",
            "reLogicAssemblyMvid",
            "reLogicResourceName",
            "reLogicResourceSha256",
            "targetTypeName",
            "targetMethodName",
            "targetMethodMetadataToken",
            "targetMethodIsStatic",
            "targetMethodReturnType",
            "targetMethodParameterCount",
            "targetMethodParameterType",
            "hostAssemblySimpleName",
            "hostAssemblyVersion",
            "hostAssemblyMvid",
            "hostAssemblySha256",
            "harmonyAssemblySimpleName",
            "harmonyAssemblyVersion",
            "harmonyAssemblyMvid",
            "harmonyAssemblySha256",
            "patchOwner",
            "evidenceFileName"
        };

        private RuntimeManifest(
            string packageId,
            string targetAssemblySimpleName,
            Version targetAssemblyVersion,
            Guid targetAssemblyMvid,
            string targetAssemblySha256,
            string reLogicAssemblySimpleName,
            Version reLogicAssemblyVersion,
            string reLogicAssemblyPublicKeyToken,
            Guid reLogicAssemblyMvid,
            string reLogicResourceName,
            string reLogicResourceSha256,
            string targetTypeName,
            string targetMethodName,
            int targetMethodMetadataToken,
            bool targetMethodIsStatic,
            string targetMethodReturnType,
            int targetMethodParameterCount,
            string targetMethodParameterType,
            string hostAssemblySimpleName,
            Version hostAssemblyVersion,
            Guid hostAssemblyMvid,
            string hostAssemblySha256,
            string harmonyAssemblySimpleName,
            Version harmonyAssemblyVersion,
            Guid harmonyAssemblyMvid,
            string harmonyAssemblySha256,
            string patchOwner,
            string evidenceFileName)
        {
            PackageId = packageId;
            TargetAssemblySimpleName = targetAssemblySimpleName;
            TargetAssemblyVersion = targetAssemblyVersion;
            TargetAssemblyMvid = targetAssemblyMvid;
            TargetAssemblySha256 = targetAssemblySha256;
            ReLogicAssemblySimpleName = reLogicAssemblySimpleName;
            ReLogicAssemblyVersion = reLogicAssemblyVersion;
            ReLogicAssemblyPublicKeyToken = reLogicAssemblyPublicKeyToken;
            ReLogicAssemblyMvid = reLogicAssemblyMvid;
            ReLogicResourceName = reLogicResourceName;
            ReLogicResourceSha256 = reLogicResourceSha256;
            TargetTypeName = targetTypeName;
            TargetMethodName = targetMethodName;
            TargetMethodMetadataToken = targetMethodMetadataToken;
            TargetMethodIsStatic = targetMethodIsStatic;
            TargetMethodReturnType = targetMethodReturnType;
            TargetMethodParameterCount = targetMethodParameterCount;
            TargetMethodParameterType = targetMethodParameterType;
            HostAssemblySimpleName = hostAssemblySimpleName;
            HostAssemblyVersion = hostAssemblyVersion;
            HostAssemblyMvid = hostAssemblyMvid;
            HostAssemblySha256 = hostAssemblySha256;
            HarmonyAssemblySimpleName = harmonyAssemblySimpleName;
            HarmonyAssemblyVersion = harmonyAssemblyVersion;
            HarmonyAssemblyMvid = harmonyAssemblyMvid;
            HarmonyAssemblySha256 = harmonyAssemblySha256;
            PatchOwner = patchOwner;
            EvidenceFileName = evidenceFileName;
        }

        internal string PackageId { get; private set; }

        internal string TargetAssemblySimpleName { get; private set; }

        internal Version TargetAssemblyVersion { get; private set; }

        internal Guid TargetAssemblyMvid { get; private set; }

        internal string TargetAssemblySha256 { get; private set; }

        internal string ReLogicAssemblySimpleName { get; private set; }

        internal Version ReLogicAssemblyVersion { get; private set; }

        internal string ReLogicAssemblyPublicKeyToken { get; private set; }

        internal Guid ReLogicAssemblyMvid { get; private set; }

        internal string ReLogicResourceName { get; private set; }

        internal string ReLogicResourceSha256 { get; private set; }

        internal string TargetTypeName { get; private set; }

        internal string TargetMethodName { get; private set; }

        internal int TargetMethodMetadataToken { get; private set; }

        internal bool TargetMethodIsStatic { get; private set; }

        internal string TargetMethodReturnType { get; private set; }

        internal int TargetMethodParameterCount { get; private set; }

        internal string TargetMethodParameterType { get; private set; }

        internal string HostAssemblySimpleName { get; private set; }

        internal Version HostAssemblyVersion { get; private set; }

        internal Guid HostAssemblyMvid { get; private set; }

        internal string HostAssemblySha256 { get; private set; }

        internal string HarmonyAssemblySimpleName { get; private set; }

        internal Version HarmonyAssemblyVersion { get; private set; }

        internal Guid HarmonyAssemblyMvid { get; private set; }

        internal string HarmonyAssemblySha256 { get; private set; }

        internal string PatchOwner { get; private set; }

        internal string EvidenceFileName { get; private set; }

        internal static RuntimeManifest Read(string path)
        {
            string[] values = StrictManifestReader.ReadValues(path, Keys);

            RequireExact(values[0], "2");
            RequirePackageId(values[1]);
            RequireCharacters(values[2], 40, IsLowerHex);
            RequireExact(values[3], "Terraria");
            // Target/dependency fields describe the build reference inputs;
            // the live game is admitted by source/object and actual ABI checks.
            new Version(values[4]);
            Guid targetMvid = ParseGuid(values[5]);
            RequireCharacters(values[6], 64, IsUpperHex);
            RequireExact(values[7], "ReLogic");
            new Version(values[8]);
            RequireExact(values[9], "null");
            Guid reLogicMvid = ParseGuid(values[10]);
            RequireExact(values[11], "Terraria.Libraries.ReLogic.ReLogic.dll");
            RequireCharacters(values[12], 64, IsUpperHex);
            RequireExact(values[13], "Terraria.Main");
            RequireExact(values[14], "Update");
            int targetToken = ParseToken(values[15]);
            RequireExact(values[16], "false");
            RequireExact(values[17], "System.Void");
            RequireExact(values[18], "1");
            RequireExact(values[19], "Microsoft.Xna.Framework.GameTime");
            RequireExact(values[20], "JueMingR.TerrariaHost");
            RequireExact(values[21], "0.0.0.0");
            Guid hostMvid = ParseGuid(values[22]);
            RequireCharacters(values[23], 64, IsUpperHex);
            RequireExact(values[24], "0Harmony");
            RequireExact(values[25], "2.4.2.0");
            Guid harmonyMvid = ParseGuid(values[26]);
            RequireExact(values[26], "024a0e6e-c8c2-437e-ad04-7b6279389c23");
            RequireExact(
                values[27],
                "7B9E756306FA3D7620E02A857C8927A6AB04973F9BD8A77D3866700A6DEAC55C");
            RequireExact(values[28], "JueMingR.Phase0S.MainUpdate");
            RequireExact(values[29], "phase-0-s-evidence.log");

            return new RuntimeManifest(
                values[1],
                values[3],
                new Version(values[4]),
                targetMvid,
                values[6],
                values[7],
                new Version(values[8]),
                values[9],
                reLogicMvid,
                values[11],
                values[12],
                values[13],
                values[14],
                targetToken,
                false,
                values[17],
                1,
                values[19],
                values[20],
                new Version(values[21]),
                hostMvid,
                values[23],
                values[24],
                new Version(values[25]),
                harmonyMvid,
                values[27],
                values[28],
                values[29]);
        }

        private static void RequireExact(string actual, string expected)
        {
            if (!String.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The Phase 0-S runtime manifest has an invalid fixed value.");
            }
        }

        private static Guid ParseGuid(string value)
        {
            Guid result;
            if (!Guid.TryParseExact(value, "D", out result) ||
                !String.Equals(result.ToString("D"), value, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The Phase 0-S runtime manifest has an invalid GUID.");
            }

            return result;
        }

        private static int ParseToken(string value)
        {
            uint result;
            if (value.Length != 10 || value[0] != '0' || value[1] != 'x')
            {
                throw new InvalidDataException("The Phase 0-S method token has an invalid format.");
            }

            for (int index = 2; index < value.Length; index++)
            {
                if (!IsUpperHex(value[index]))
                {
                    throw new InvalidDataException("The Phase 0-S method token has an invalid format.");
                }
            }

            if (!UInt32.TryParse(
                    value.Substring(2),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out result) ||
                result > Int32.MaxValue)
            {
                throw new InvalidDataException("The Phase 0-S method token is invalid.");
            }

            return (int)result;
        }

        private static void RequirePackageId(string value)
        {
            if (value.Length < 1 || value.Length > 64)
            {
                throw new InvalidDataException("The Phase 0-S package id has an invalid length.");
            }

            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                if (!IsAsciiLetterOrDigit(character) && character != '.' && character != '-')
                {
                    throw new InvalidDataException("The Phase 0-S package id has an invalid character.");
                }
            }
        }

        private static void RequireCharacters(string value, int length, Func<char, bool> predicate)
        {
            if (value.Length != length)
            {
                throw new InvalidDataException("The Phase 0-S runtime manifest field has an invalid length.");
            }

            for (int index = 0; index < value.Length; index++)
            {
                if (!predicate(value[index]))
                {
                    throw new InvalidDataException("The Phase 0-S runtime manifest field has an invalid character.");
                }
            }
        }

        private static bool IsAsciiLetterOrDigit(char character)
        {
            return (character >= 'A' && character <= 'Z') ||
                (character >= 'a' && character <= 'z') ||
                (character >= '0' && character <= '9');
        }

        private static bool IsLowerHex(char character)
        {
            return (character >= '0' && character <= '9') ||
                (character >= 'a' && character <= 'f');
        }

        private static bool IsUpperHex(char character)
        {
            return (character >= '0' && character <= '9') ||
                (character >= 'A' && character <= 'F');
        }
    }

    internal static class StrictManifestReader
    {
        internal static string[] ReadValues(string path, string[] expectedKeys)
        {
            RejectUtf8Bom(path);
            string[] lines = File.ReadAllLines(path, new UTF8Encoding(false, true));
            if (lines.Length != expectedKeys.Length)
            {
                throw new InvalidDataException("The Phase 0-S runtime manifest has an invalid line count.");
            }

            string[] values = new string[lines.Length];
            for (int index = 0; index < lines.Length; index++)
            {
                int separator = lines[index].IndexOf('=');
                if (separator <= 0 || separator != lines[index].LastIndexOf('=') ||
                    !String.Equals(
                        lines[index].Substring(0, separator),
                        expectedKeys[index],
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The Phase 0-S runtime manifest has an invalid field.");
                }

                values[index] = lines[index].Substring(separator + 1);
            }

            return values;
        }

        private static void RejectUtf8Bom(string path)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length >= 3 &&
                    stream.ReadByte() == 0xEF &&
                    stream.ReadByte() == 0xBB &&
                    stream.ReadByte() == 0xBF)
                {
                    throw new InvalidDataException("The Phase 0-S runtime manifest must not have a BOM.");
                }
            }
        }
    }

    internal static class AssemblyIdentity
    {

        // Game identity is captured from this launch. Build reference versions,
        // hashes and MVIDs remain provenance, never a product allow-list.
        internal static void VerifyGameTarget(Assembly assembly,string path)
        {
            string expected=Path.GetFullPath(path);
            if(assembly==null || assembly.IsDynamic || assembly.ReflectionOnly ||
                assembly.GetName().Name!="Terraria" ||
                !String.Equals(Path.GetFullPath(assembly.Location),expected,StringComparison.OrdinalIgnoreCase) ||
                assembly.EntryPoint==null || assembly.GetType("Terraria.Main",false,false)==null)
                throw new InvalidDataException("The live Terraria client object or path is invalid.");
            for(var item=new FileInfo(expected) as FileSystemInfo;item!=null;item=item is FileInfo?((FileInfo)item).Directory:((DirectoryInfo)item).Parent)
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("The Terraria path contains a reparse point.");
            if(!String.Equals(AssemblyName.GetAssemblyName(expected).FullName,assembly.FullName,StringComparison.Ordinal))
                throw new InvalidDataException("The Terraria file no longer matches the loaded object.");
            PortableExecutableKinds kind;ImageFileMachine machine;
            assembly.ManifestModule.GetPEKind(out kind,out machine);
            if(IntPtr.Size!=4 || machine!=ImageFileMachine.I386 || (kind&PortableExecutableKinds.ILOnly)==0)
                throw new InvalidDataException("The live Terraria CLR/architecture is not compatible with this x86 payload.");
            int count=0;Assembly match=null;
            foreach(var candidate in AppDomain.CurrentDomain.GetAssemblies())
                if(candidate.GetName().Name=="Terraria"){count++;match=candidate;}
            if(count!=1 || !ReferenceEquals(match,assembly))throw new InvalidDataException("The live Terraria assembly is not unique.");
        }

        internal static void VerifyLoadedReLogic(Assembly assembly)
        {
            if(assembly==null || assembly.IsDynamic || assembly.ReflectionOnly || assembly.GetName().Name!="ReLogic")
                throw new InvalidDataException("The loaded ReLogic object is invalid.");
        }

        internal static void VerifyGameReLogicSource(Assembly targetAssembly,Assembly reLogicAssembly)
        {
            VerifyLoadedReLogic(reLogicAssembly);
            AssemblyName reference=null;
            foreach(var item in targetAssembly.GetReferencedAssemblies())
                if(item.Name=="ReLogic")
                {
                    if(reference!=null)throw new InvalidDataException("The Terraria ReLogic reference is ambiguous.");
                    reference=item;
                }
            if(reference==null || !String.Equals(reference.FullName,reLogicAssembly.FullName,StringComparison.Ordinal))
                throw new InvalidDataException("ReLogic does not match this Terraria client's actual reference.");
            string resource=null;
            foreach(string name in targetAssembly.GetManifestResourceNames())
                if(name.EndsWith(".ReLogic.dll",StringComparison.Ordinal))
                {
                    if(resource!=null)throw new InvalidDataException("The Terraria ReLogic resource is ambiguous.");
                    resource=name;
                }
            if(resource!=null)
            {
                using(var stream=targetAssembly.GetManifestResourceStream(resource))
                using(var bytes=new MemoryStream())
                {
                    if(stream==null || stream.Length<1 || stream.Length>67108864)throw new InvalidDataException("The Terraria ReLogic resource is invalid.");
                    stream.CopyTo(bytes);
                    // Reflection-only metadata never executes dependency code.
                    // Compare to this game's resource, not the old baseline DLL.
                    byte[] image=bytes.ToArray();string metadataKey;
                    using(var input=new MemoryStream(image,false))metadataKey="JueMingR.GameDependencyMetadata."+ComputeSha256(input);
                    // Bootstrap's queued recheck and Host entry run in this
                    // same AppDomain. CLR cannot reflection-load these bytes
                    // repeatedly. Reuse only metadata already read from the
                    // identical resource bytes, never a simple-name match.
                    Lazy<Assembly> metadata;
                    lock(AppDomain.CurrentDomain)
                    {
                        metadata=AppDomain.CurrentDomain.GetData(metadataKey) as Lazy<Assembly>;
                        if(metadata==null)
                        {
                            metadata=new Lazy<Assembly>(()=>Assembly.ReflectionOnlyLoad(image),LazyThreadSafetyMode.ExecutionAndPublication);
                            AppDomain.CurrentDomain.SetData(metadataKey,metadata);
                        }
                    }
                    // Do not hold the publication lock through AssemblyLoad.
                    var embedded=metadata.Value;
                    if(embedded.FullName!=reLogicAssembly.FullName ||
                        embedded.ManifestModule.ModuleVersionId!=reLogicAssembly.ManifestModule.ModuleVersionId)
                        throw new InvalidDataException("ReLogic is not this Terraria client's embedded dependency.");
                }
                return;
            }
            string expected=Path.Combine(Path.GetDirectoryName(targetAssembly.Location),"ReLogic.dll");
            if(String.IsNullOrEmpty(reLogicAssembly.Location) ||
                !String.Equals(Path.GetFullPath(reLogicAssembly.Location),expected,StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(expected)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0 ||
                AssemblyName.GetAssemblyName(expected).FullName!=reference.FullName)
                throw new InvalidDataException("ReLogic is not an ordinary dependency beside this Terraria client.");
        }

        internal static int CountLoaded(string simpleName)
        {
            int count = 0;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (String.Equals(assembly.GetName().Name, simpleName, StringComparison.Ordinal))
                {
                    count++;
                }
            }

            return count;
        }

        internal static void VerifyFileNameAndVersion(
            string path,
            string expectedSimpleName,
            Version expectedVersion)
        {
            AssemblyName name = AssemblyName.GetAssemblyName(path);
            if (!String.Equals(name.Name, expectedSimpleName, StringComparison.Ordinal) ||
                !Equals(name.Version, expectedVersion))
            {
                throw new InvalidDataException("A Phase 0-S assembly file identity does not match.");
            }
        }

        internal static void VerifyFileHash(string path, string expectedSha256)
        {
            if (!String.Equals(ComputeSha256(path), expectedSha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException("A Phase 0-S assembly hash does not match.");
            }
        }

        internal static void VerifyLoaded(
            Assembly assembly,
            string expectedPath,
            string expectedSimpleName,
            Version expectedVersion,
            Guid expectedMvid,
            string expectedSha256)
        {
            string fullExpectedPath = Path.GetFullPath(expectedPath);
            string fullActualPath = Path.GetFullPath(assembly.Location);
            AssemblyName name = assembly.GetName();
            if (!String.Equals(fullActualPath, fullExpectedPath, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(name.Name, expectedSimpleName, StringComparison.Ordinal) ||
                !Equals(name.Version, expectedVersion) ||
                assembly.ManifestModule.ModuleVersionId != expectedMvid)
            {
                throw new InvalidDataException("A loaded Phase 0-S assembly identity does not match.");
            }

            VerifyFileHash(fullExpectedPath, expectedSha256);
        }

        internal static void VerifyUniqueLoaded(
            Assembly expectedAssembly,
            string expectedPath,
            string expectedSimpleName,
            Version expectedVersion,
            Guid expectedMvid,
            string expectedSha256)
        {
            int count = 0;
            Assembly matchedAssembly = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (String.Equals(assembly.GetName().Name, expectedSimpleName, StringComparison.Ordinal))
                {
                    count++;
                    matchedAssembly = assembly;
                }
            }

            if (count != 1 || !ReferenceEquals(matchedAssembly, expectedAssembly))
            {
                throw new InvalidDataException("A loaded Phase 0-S assembly is not unique.");
            }

            VerifyLoaded(
                expectedAssembly,
                expectedPath,
                expectedSimpleName,
                expectedVersion,
                expectedMvid,
                expectedSha256);
        }

        internal static void VerifyReLogicBinding(
            Assembly targetAssembly,
            Assembly reLogicAssembly,
            RuntimeManifest manifest)
        {
            VerifyGameReLogicSource(targetAssembly,reLogicAssembly);

            int count = 0;
            Assembly match = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (String.Equals(
                        assembly.GetName().Name,
                        manifest.ReLogicAssemblySimpleName,
                        StringComparison.Ordinal))
                {
                    count++;
                    match = assembly;
                }
            }

            if (count != 1 || !ReferenceEquals(match, reLogicAssembly))
            {
                throw new InvalidDataException("The loaded ReLogic assembly is not unique.");
            }

        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 algorithm = SHA256.Create())
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = algorithm.ComputeHash(stream);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int index = 0; index < hash.Length; index++)
                {
                    builder.Append(hash[index].ToString("X2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }

        private static string ComputeSha256(Stream stream)
        {
            using (SHA256 algorithm = SHA256.Create())
            {
                byte[] hash = algorithm.ComputeHash(stream);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                for (int index = 0; index < hash.Length; index++)
                {
                    builder.Append(hash[index].ToString("X2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }
    }

    internal static class EvidenceWriter
    {
        private static readonly string[] EventNames =
        {
            "TERRARIA_ASSEMBLY_READY",
            "HARMONY_READY",
            "HOOK_INSTALLED",
            "MAIN_UPDATE_POSTFIX_FIRED",
            "RUNTIME_HANDOFF_COMPLETE"
        };

        internal static void AppendEvent(string path, string packageId, int sequence, string eventName)
        {
            if (sequence < 2 || sequence > EventNames.Length ||
                !String.Equals(eventName, EventNames[sequence - 1], StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The Phase 0-S evidence event is invalid.");
            }

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            {
                string[] lines = ReadAllLines(stream);
                if (lines.Length != sequence - 1)
                {
                    throw new InvalidDataException("The Phase 0-S evidence prefix has an invalid length.");
                }

                VerifySuccessPrefix(lines, packageId);
                stream.Position = stream.Length;
                WriteAndFlush(stream, FormatEvent(packageId, sequence, eventName));
            }
        }

        internal static void TryAppendError(
            string path,
            string packageId,
            string stage,
            string code,
            string exceptionType,
            string missingAssemblyIdentity,
            bool cleanupSecondary)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                {
                    string[] lines = ReadAllLines(stream);
                    int successCount = cleanupSecondary ? lines.Length - 1 : lines.Length;
                    // The first runtime failure may follow all five successful
                    // startup events. Keep the same single bounded error record.
                    if (successCount < 1 || successCount > EventNames.Length)
                    {
                        return;
                    }

                    string[] successLines = new string[successCount];
                    Array.Copy(lines, successLines, successCount);
                    VerifySuccessPrefix(successLines, packageId);
                    if (cleanupSecondary &&
                        !IsPrimaryPatchError(lines[lines.Length - 1], packageId))
                    {
                        return;
                    }

                    stream.Position = stream.Length;
                    string line = String.Join(
                        "|",
                        "PHASE0S",
                        "1",
                        packageId,
                        "ERROR",
                        stage,
                        code,
                        exceptionType);
                    if (missingAssemblyIdentity != null)
                    {
                        line += "|" + missingAssemblyIdentity;
                    }

                    WriteAndFlush(
                        stream,
                        line);
                }
            }
            catch (Exception)
            {
                // Error evidence is best-effort and must never escape into the game.
            }
        }

        private static bool IsPrimaryPatchError(string line, string packageId)
        {
            string[] fields = line.Split('|');
            return (fields.Length == 7 || fields.Length == 8) &&
                String.Equals(fields[0], "PHASE0S", StringComparison.Ordinal) &&
                String.Equals(fields[1], "1", StringComparison.Ordinal) &&
                String.Equals(fields[2], packageId, StringComparison.Ordinal) &&
                String.Equals(fields[3], "ERROR", StringComparison.Ordinal) &&
                String.Equals(fields[4], "PATCH", StringComparison.Ordinal) &&
                String.Equals(fields[5], "PATCH_FAILED", StringComparison.Ordinal);
        }

        private static string FormatEvent(string packageId, int sequence, string eventName)
        {
            return String.Join(
                "|",
                "PHASE0S",
                "1",
                packageId,
                sequence.ToString("D2", CultureInfo.InvariantCulture),
                eventName,
                DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                Thread.CurrentThread.ManagedThreadId.ToString(CultureInfo.InvariantCulture));
        }

        private static void WriteAndFlush(FileStream stream, string line)
        {
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false, true), 1024, true))
            {
                writer.WriteLine(line);
                writer.Flush();
                stream.Flush(true);
            }
        }

        private static string[] ReadAllLines(FileStream stream)
        {
            if (stream.Length >= 3)
            {
                int first = stream.ReadByte();
                int second = stream.ReadByte();
                int third = stream.ReadByte();
                if (first == 0xEF && second == 0xBB && third == 0xBF)
                {
                    throw new InvalidDataException("The Phase 0-S evidence must not have a BOM.");
                }
            }

            stream.Position = 0;
            using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false, true), false, 1024, true))
            {
                string contents = reader.ReadToEnd();
                if (contents.Length == 0)
                {
                    return new string[0];
                }

                string normalized = contents.Replace("\r\n", "\n");
                if (!normalized.EndsWith("\n", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The Phase 0-S evidence line is incomplete.");
                }

                normalized = normalized.Substring(0, normalized.Length - 1);
                if (normalized.IndexOf('\r') >= 0)
                {
                    throw new InvalidDataException("The Phase 0-S evidence has invalid line endings.");
                }

                return normalized.Split(new[] { '\n' }, StringSplitOptions.None);
            }
        }

        private static void VerifySuccessPrefix(string[] lines, string packageId)
        {
            for (int index = 0; index < lines.Length; index++)
            {
                string[] fields = lines[index].Split('|');
                int threadId;
                DateTimeOffset timestamp;
                if (fields.Length != 7 ||
                    !String.Equals(fields[0], "PHASE0S", StringComparison.Ordinal) ||
                    !String.Equals(fields[1], "1", StringComparison.Ordinal) ||
                    !String.Equals(fields[2], packageId, StringComparison.Ordinal) ||
                    !String.Equals(fields[3], (index + 1).ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
                    !String.Equals(fields[4], EventNames[index], StringComparison.Ordinal) ||
                    !fields[5].EndsWith("Z", StringComparison.Ordinal) ||
                    !DateTimeOffset.TryParseExact(
                        fields[5],
                        "O",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out timestamp) ||
                    timestamp.Offset != TimeSpan.Zero ||
                    !Int32.TryParse(fields[6], NumberStyles.None, CultureInfo.InvariantCulture, out threadId) ||
                    threadId <= 0 ||
                    !String.Equals(fields[6], threadId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    throw new InvalidDataException("The Phase 0-S evidence prefix is invalid.");
                }
            }
        }
    }
}
