using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using static NativeWorldTextProbe.NativeJourneyCloseAdmissionChecks;

namespace NativeWorldTextProbe
{
    // Real detours on small, isolated bodies. Count emissions using an existing
    // transpiler, independently of the production collection and patch metadata.
    internal static class NativeStartupHookChecks
    {
        private static int emissions, rejected;
        private static string trace;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Body(int value)
        {
            trace += "B";
            if (value < 0) throw new ArgumentException();
            return value;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Other() { trace += "O"; }
        private static void Before(int value, out int __state) { trace += "P"; __state = value; }
        private static void Early() { trace += "E"; }
        private static void After(int __state, ref int __result) { trace += "A"; __result += __state; }
        private static void Finally(int __state) { trace += "F" + __state; }
        private static IEnumerable<CodeInstruction> Count(IEnumerable<CodeInstruction> instructions)
        { emissions++; return instructions; }
        private static IEnumerable<CodeInstruction> Reject(IEnumerable<CodeInstruction> instructions)
        { rejected++; throw new InvalidOperationException("isolated hook ABI mismatch"); }

        // The Tools snapshot alone cannot prove that constructors encountered
        // before commit installed their real consumers. Compare the three
        // original outlets and the relative order shared with other owners.
        internal static bool HasWhipCallbacks()
        {
            const string whip = "JueMingR.Combat.WhipAutoSwitch";
            const string tools = "JueMingR.Tools", companions = "JueMingR.Companions";
            bool Ordered(MethodInfo target, IEnumerable<Patch> entries, string callback, string prior = null, string later = null)
            {
                var patches = entries.ToArray();
                var owned = patches.Where(p => p.owner == whip).ToArray();
                if (owned.Length != 1 || owned[0].PatchMethod.Name != callback) return false;
                var sorted = PatchProcessor.GetSortedPatchMethods(target, patches);
                int at = sorted.IndexOf(owned[0].PatchMethod);
                bool Has(string owner, IEnumerable<MethodInfo> slice) =>
                    patches.Any(p => p.owner == owner && slice.Contains(p.PatchMethod));
                return at >= 0 && (prior == null || Has(prior, sorted.Take(at))) &&
                    (later == null || Has(later, sorted.Skip(at + 1)));
            }
            var item = AccessTools.DeclaredMethod(typeof(Terraria.Player), "ItemCheck", Type.EmptyTypes);
            var shot = AccessTools.DeclaredMethod(typeof(Terraria.Player), "ItemCheck_Shoot",
                new[] { typeof(int), typeof(Terraria.Item), typeof(int), typeof(bool) });
            var damage = AccessTools.DeclaredMethod(typeof(Terraria.Projectile), "Damage_PVE_Inner",
                new[] { typeof(int), typeof(Terraria.NPC), typeof(Microsoft.Xna.Framework.Rectangle),
                    typeof(float), typeof(int[]), typeof(bool).MakeByRefType() });
            var itemHooks = Harmony.GetPatchInfo(item);
            var shotHooks = Harmony.GetPatchInfo(shot);
            var hitHooks = Harmony.GetPatchInfo(damage);
            return itemHooks != null && shotHooks != null && hitHooks != null &&
                Ordered(item, itemHooks.Transpilers, "ItemWindow") &&
                Ordered(item, itemHooks.Finalizers, "ItemFinal", tools, companions) &&
                Ordered(shot, shotHooks.Prefixes, "ShotBefore", tools) &&
                Ordered(shot, shotHooks.Finalizers, "ShotFinal", tools) &&
                Ordered(damage, hitHooks.Transpilers, "HitOutlets", "JueMingR.Combat.ProjectileReceipts", companions);
        }

        internal static void Run(Assembly host)
        {
            Type type = host.GetType("JueMingR.TerrariaHost.StartupHooks", true);
            Type fixture = typeof(NativeStartupHookChecks);
            MethodInfo body = fixture.GetMethod(nameof(Body), Flags), other = fixture.GetMethod(nameof(Other), Flags);
            var initial = new Harmony("JueMingR.Tests.Startup.Prior");
            var a = new Harmony("JueMingR.Tests.Startup.First");
            var b = new Harmony("JueMingR.Tests.Startup.Second");
            HarmonyMethod Hook(string name) => new HarmonyMethod(fixture, name);
            void Install(Action action, Action<Exception> failure, Action ready = null)
                => type.GetMethod("Install", Flags).Invoke(null, new object[] { action, failure, ready });
            void Snapshot(Action action) => type.GetMethod("AfterCommit", Flags).Invoke(null, new object[] { action });
            void Add(Harmony owner, MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null,
                HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
            {
                // Supply fixture bodies after the four Terraria declarations'
                // allow-list. Production groups and rollback are unchanged.
                object scope = type.GetField("collecting", Flags).GetValue(null);
                type.GetMethod("Enqueue", Flags).Invoke(scope,
                    new object[] { owner, target, prefix, postfix, transpiler, finalizer });
            }
            void Batch(Action plan, bool commit = true)
            {
                using (var scope = (IDisposable)Activator.CreateInstance(type, true))
                {
                    Require(type.GetField("collecting", Flags).GetValue(null) == scope, "verified Harmony batch binding");
                    plan();
                    if (commit) type.GetMethod("Commit", Flags).Invoke(scope, null);
                }
                Require(type.GetField("collecting", Flags).GetValue(null) == null, "composition retired on this thread");
            }
            bool Owns(Harmony owner, MethodInfo target) => Harmony.GetPatchInfo(target)?.Owners.Contains(owner.Id) == true;
            void Fail(Exception error) { throw new InvalidOperationException("Unexpected install failure", error); }
            try
            {
                initial.Patch(body, transpiler: Hook(nameof(Count)));
                emissions = rejected = 0;
                int ready = 0, failed = 0;
                bool? result = null;
                Snapshot(() => result = true);
                Require(result == true, "standalone availability snapshot is synchronous");
                result = null;
                Batch(() =>
                {
                    Install(() => Add(a, body, Hook(nameof(Before)), Hook(nameof(After)), finalizer: Hook(nameof(Finally))),
                        Fail, () => ready++);
                    var early = Hook(nameof(Early)); early.priority = Priority.First;
                    Install(() => Add(b, body, early), Fail, () => ready++);
                    Snapshot(() => result = ready == 2);
                    Require(ready == 0 && result == null && emissions == 0 && !Owns(a, body), "no partial publication before commit");
                });
                Require(result == true && ready == 2 && emissions == 1 && Owns(a, body) && Owns(b, body) && Owns(initial, body),
                    "two owners and a preexisting transpiler produce one real wrapper");
                trace = "";
                Require(Body(3) == 6 && trace == "EPBAF3", "priority, original, state, result and normal finalizer");
                trace = "";
                try { Body(-2); } catch (ArgumentException) { }
                Require(trace == "EPBF-2", "exceptional finalizer preserves prefix state and skips postfix");
                a.Unpatch(body, HarmonyPatchType.All, a.Id);
                trace = "";
                Require(Body(3) == 3 && trace == "EB" && Owns(initial, body), "remove one owner without disabling another");
                b.Unpatch(body, HarmonyPatchType.All, b.Id);

                Batch(() =>
                {
                    Install(() =>
                    {
                        Add(a, body, Hook(nameof(Early)));
                        Add(a, other, transpiler: Hook(nameof(Reject)));
                        Add(a, other, Hook(nameof(Early)));
                    }, error => { failed++; a.Unpatch(body, HarmonyPatchType.All, a.Id); });
                    Install(() => { Add(b, body, Hook(nameof(Early))); Add(b, other, Hook(nameof(Early))); }, Fail, () => ready++);
                    Snapshot(() => result = Owns(a, body));
                });
                trace = ""; Other();
                Require(result == false && rejected == 2 && failed == 1 && ready == 3 && trace == "EO" && !Owns(a, body) && Owns(b, body) &&
                    !Owns(a, other) && Owns(b, other) && Owns(initial, body),
                    "rejected combined wrapper retries in order, removes earlier target and skips failed owner's tail");
                b.Unpatch(body, HarmonyPatchType.All, b.Id);
                int previous = emissions;
                Batch(() => Install(() =>
                {
                    Install(() => Add(a, body, Hook(nameof(Early))), Fail, () => ready++);
                    throw new InvalidOperationException("isolated parent setup failure");
                }, error => failed++));
                Batch(() => Install(() => Add(a, body, Hook(nameof(Early))), error => failed++), false);
                Require(emissions == previous && !Owns(a, body) && failed == 3 && ready == 3,
                    "nested registration cancelled by parent and aborted composition never publishes");

                Batch(() => Install(() =>
                {
                    Add(a, body, Hook(nameof(Early)));
                    Install(() => Add(b, body, transpiler: Hook(nameof(Reject))),
                        error => failed++, () => ready += 10);
                }, Fail, () => ready++));
                trace = "";
                Require(Body(5) == 5 && trace == "EB" && rejected == 4 && failed == 4 && ready == 4 &&
                    Owns(a, body) && !Owns(b, body) && Owns(initial, body),
                    "optional nested hook rejection preserves its parent and preexisting owner");
                a.Unpatch(body, HarmonyPatchType.All, a.Id);

                // Interrupt only this scope after Harmony has actually published.
                // The second publication must restore the prior detour and metadata
                // before replay. No Harmony method or global state is intercepted.
                int published = 0;
                bool restored = false;
                Batch(() =>
                {
                    object scope = type.GetField("collecting", Flags).GetValue(null);
                    object binding = type.GetField("batch", Flags).GetValue(scope);
                    FieldInfo field = binding.GetType().GetField("publish", Flags);
                    var original = (Action<MethodBase, MethodInfo, PatchInfo>)field.GetValue(binding);
                    Action<MethodBase, MethodInfo, PatchInfo> interrupt = (target, replacement, info) =>
                    {
                        original(target, replacement, info);
                        if (++published == 1) throw new InvalidOperationException("isolated publication failure");
                        trace = "";
                        restored = Body(4) == 4 && trace == "B" && Owns(initial, body) && !Owns(a, body) && !Owns(b, body);
                    };
                    field.SetValue(binding, interrupt);
                    Install(() => Add(a, body, Hook(nameof(Early))), Fail);
                    Install(() => Add(b, body, Hook(nameof(Before)), Hook(nameof(After))), Fail);
                });
                trace = "";
                Require(published == 2 && restored && Body(4) == 8 && trace == "EPBA" &&
                    Harmony.GetPatchInfo(body).Prefixes.Count == 2 && Owns(initial, body),
                    "failed publication restores both parts before replay without duplicate callbacks");
                Console.WriteLine("PASS startup hooks: one emission, owner order, state, fault isolation, abort and owner-only removal.");
            }
            finally
            {
                foreach (var owner in new[] { a, b, initial })
                    foreach (var target in new[] { body, other })
                        if (Owns(owner, target)) owner.Unpatch(target, HarmonyPatchType.All, owner.Id);
            }
        }
    }
}
