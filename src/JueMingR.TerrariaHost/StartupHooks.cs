using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Terraria;

namespace JueMingR.TerrariaHost
{
    // Only the synchronous feature composition on this thread can collect hooks.
    // Bootstrap, standalone installs, other Harmony users and gameplay stay direct.
    internal sealed class StartupHooks : IDisposable
    {
        [ThreadStatic] private static StartupHooks collecting;
        internal static bool IsCollecting => collecting != null;
        private readonly HarmonyBatch batch;
        private readonly List<Request> requests = new List<Request>();
        private readonly List<Installation> installations = new List<Installation>();
        private Installation installing;
        private bool committed;
        private Action snapshots;

        internal StartupHooks()
        {
            if (collecting != null) throw new InvalidOperationException("Nested startup hook batch.");
            batch = HarmonyBatch.Bind();
            if (batch != null) collecting = this;
        }

        // One failure boundary may own several Harmony IDs. Nested optional sets
        // (Blueprint payloads) fail independently but retire with their parent.
        private sealed class Installation
        {
            internal Installation Parent;
            internal Action<Exception> Failure;
            internal Action Ready;
            internal bool Active => Failure != null && (Parent == null || Parent.Active);
            internal void Fail(Exception error)
            {
                Action<Exception> cleanup = Failure;
                Failure = null;
                cleanup(error);
            }
        }

        internal static void Install(Action install, Action<Exception> failure, Action ready = null)
        {
            var scope = collecting;
            if (scope == null)
            {
                try { install(); ready?.Invoke(); }
                catch (Exception error) { failure(error); }
                return;
            }
            var owner = new Installation { Parent = scope.installing, Failure = failure, Ready = ready };
            scope.installations.Add(owner);
            scope.installing = owner;
            try { install(); }
            catch (Exception error) { owner.Fail(error); }
            finally { scope.installing = owner.Parent; }
        }

        // Fishing and Combat capture Tools.Available once, only after all its
        // hooks have succeeded or rolled back. Outside composition this is
        // still an immediate constructor snapshot, never a gameplay dependency.
        internal static void AfterCommit(Action snapshot)
        {
            if (collecting == null) snapshot();
            else collecting.snapshots += snapshot;
        }

        private sealed class Request
        {
            internal Installation Owner;
            internal Harmony Harmony;
            internal MethodInfo Target;
            internal HarmonyMethod Prefix, Postfix, Transpiler, Finalizer;
        }

        internal static void Patch(Harmony harmony, MethodInfo target, HarmonyMethod prefix = null,
            HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            // Keep the existing ABI checks and declaration order. Only these large
            // non-inlinable bodies can wait until their callees are installed.
            var scope = collecting;
            if (scope?.installing != null && target != null &&
                ((target.DeclaringType == typeof(Projectile) && target.Name == "AI") ||
                 (target.DeclaringType == typeof(MessageBuffer) && target.Name == "GetData") ||
                 (target.DeclaringType == typeof(Player) && target.Name == "Update") ||
                 (target.DeclaringType == typeof(NPC) && target.Name == "HitEffect")))
            {
                scope.Enqueue(harmony, target, prefix, postfix, transpiler, finalizer);
                return;
            }
            harmony.Patch(target, prefix, postfix, transpiler, finalizer);
        }

        private void Enqueue(Harmony harmony, MethodInfo target, HarmonyMethod prefix,
            HarmonyMethod postfix, HarmonyMethod transpiler, HarmonyMethod finalizer)
        {
            requests.Add(new Request { Owner = installing, Harmony = harmony, Target = target,
                Prefix = prefix, Postfix = postfix, Transpiler = transpiler, Finalizer = finalizer });
        }

        internal void Commit()
        {
            collecting = null;
            foreach (var group in requests.GroupBy(r => r.Target))
            {
                var active = group.Where(r => r.Owner.Active).ToArray();
                if (active.Length > 1 && batch.TryApply(group.Key, active)) continue;
                // Replay a rejected wrapper in declaration order. The original
                // handler removes earlier targets and cancels later requests.
                foreach (var r in active)
                {
                    if (!r.Owner.Active) continue;
                    try { r.Harmony.Patch(r.Target, r.Prefix, r.Postfix, r.Transpiler, r.Finalizer); }
                    catch (Exception error) { r.Owner.Fail(error); }
                }
            }
            foreach (var owner in installations)
                if (owner.Active) owner.Ready?.Invoke();
            snapshots?.Invoke();
            committed = true;
        }

        public void Dispose()
        {
            collecting = null;
            if (committed) return;
            // An unrelated constructor may abort composition. No partial set may
            // publish Ready or leak into the next install. Keep the primary error.
            var aborted = new OperationCanceledException("Runtime composition aborted.");
            foreach (var owner in installations)
                if (owner.Parent == null && owner.Active)
                    try { owner.Fail(aborted); } catch (Exception) { }
        }

        // The verified 2.4.2 PatchProcessor has no public multi-owner operation.
        // Use its exact lock and its own serializer, ordering and detour code.
        // Any other binary or inaccessible binding takes Harmony.Patch throughout.
        private sealed class HarmonyBatch
        {
            private readonly object gate;
            private readonly Func<MethodBase, PatchInfo> read;
            private readonly Func<MethodBase, PatchInfo, MethodInfo> wrap;
            private readonly Action<MethodBase, MethodInfo, PatchInfo> publish;
            private delegate void Add(PatchInfo info, string owner, HarmonyMethod[] hooks);
            private readonly Add prefix, postfix, transpiler, finalizer;

            internal static HarmonyBatch Bind()
            {
                var assembly = typeof(Harmony).Assembly;
                if (assembly.ManifestModule.ModuleVersionId != new Guid("024a0e6e-c8c2-437e-ad04-7b6279389c23")) return null;
                try { return new HarmonyBatch(assembly); }
                catch (Exception) { return null; }
            }

            private HarmonyBatch(Assembly assembly)
            {
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                gate = typeof(PatchProcessor).GetField("locker", flags).GetValue(null) ?? throw new MissingFieldException();
                Type state = assembly.GetType("HarmonyLib.HarmonySharedState", true);
                Type functions = assembly.GetType("HarmonyLib.PatchFunctions", true);
                read = (Func<MethodBase, PatchInfo>)state.GetMethod("GetPatchInfo", flags).CreateDelegate(typeof(Func<MethodBase, PatchInfo>));
                wrap = (Func<MethodBase, PatchInfo, MethodInfo>)functions.GetMethod("UpdateWrapper", flags).CreateDelegate(typeof(Func<MethodBase, PatchInfo, MethodInfo>));
                publish = (Action<MethodBase, MethodInfo, PatchInfo>)state.GetMethod("UpdatePatchInfo", flags).CreateDelegate(typeof(Action<MethodBase, MethodInfo, PatchInfo>));
                prefix = Adder("AddPrefixes");
                postfix = Adder("AddPostfixes");
                transpiler = Adder("AddTranspilers");
                finalizer = Adder("AddFinalizers");
            }

            private static Add Adder(string name) =>
                (Add)typeof(PatchInfo).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate(typeof(Add));

            internal bool TryApply(MethodBase target, Request[] additions)
            {
                lock (gate)
                {
                    // GetPatchInfo deserializes a private copy under this lock.
                    // Preserve prior owners and append each declaration separately
                    // so Harmony assigns exactly the same per-kind patch indices.
                    PatchInfo previous;
                    MethodInfo replacement;
                    PatchInfo next;
                    try
                    {
                        previous = read(target) ?? new PatchInfo();
                        next = read(target) ?? new PatchInfo();
                        foreach (var r in additions)
                        {
                            string id = r.Harmony.Id;
                            if (r.Prefix != null) prefix(next, id, new[] { r.Prefix });
                            if (r.Postfix != null) postfix(next, id, new[] { r.Postfix });
                            if (r.Transpiler != null) transpiler(next, id, new[] { r.Transpiler });
                            if (r.Finalizer != null) finalizer(next, id, new[] { r.Finalizer });
                        }
                        replacement = wrap(target, next);
                    }
                    catch (Exception) { return false; }
                    try { publish(target, replacement, next); }
                    catch (Exception)
                    {
                        // The detour already changed. Restore both parts before
                        // replay; do not continue if Harmony cannot restore them.
                        publish(target, wrap(target, previous), previous);
                        return false;
                    }
                    return true;
                }
            }
        }
    }
}
