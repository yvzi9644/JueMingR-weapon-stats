using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Items;

namespace JueMingR.TerrariaHost.Combat
{
    // These hooks observe three native outlets. Installation/failure belongs
    // to Auto Whip Switch alone, even though the flail also observes StrikeNPC.
    internal sealed class WhipCombatHooks : IDisposable
    {
        private static WhipAutoSwitch current;
        private readonly Harmony harmony = new Harmony("JueMingR.Combat.WhipAutoSwitch");
        private readonly List<MethodBase> patched = new List<MethodBase>();

        internal WhipCombatHooks(WhipAutoSwitch owner)
        {
            if (current != null) throw new InvalidOperationException("Whip hooks already installed.");
            current = Owner = owner;
            try
            {
                Patch(typeof(Player), "ItemCheck", Type.EmptyTypes, nameof(ItemWindow), finalizer: nameof(ItemFinal));
                Patch(typeof(Player), "ItemCheck_Shoot",
                    new[] { typeof(int), typeof(Item), typeof(int), typeof(bool) },
                    prefix: nameof(ShotBefore), finalizer: nameof(ShotFinal));
                Patch(typeof(Projectile), "Damage_PVE_Inner",
                    new[] { typeof(int), typeof(NPC), typeof(Rectangle), typeof(float), typeof(int[]), typeof(bool).MakeByRefType() },
                    nameof(HitOutlets));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void Patch(Type type, string method, Type[] parameters, string transpiler = null, string prefix = null, string finalizer = null)
        {
            var original = AccessTools.DeclaredMethod(type, method, parameters);
            if (original?.GetMethodBody() == null) throw new MissingMethodException(type.Name, method);
            patched.Add(original);
            harmony.Patch(original, prefix: Hook(prefix), transpiler: Hook(transpiler), finalizer: Hook(finalizer));
        }

        private static HarmonyMethod Hook(string name)
        {
            return name == null ? null : new HarmonyMethod(Method(name));
        }

        private static MethodInfo Method(string name)
        {
            return AccessTools.DeclaredMethod(typeof(WhipCombatHooks), name);
        }

        private static IEnumerable<CodeInstruction> ItemWindow(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var pendingReuse = AccessTools.DeclaredField(typeof(Player), nameof(Player.pendingItemReuse));
            if (code.Count < 4 || code[0].opcode != OpCodes.Ldarg_0 || code[1].opcode != OpCodes.Ldc_I4_0 ||
                code[2].opcode != OpCodes.Stfld || !Equals(code[2].operand, pendingReuse))
                throw new InvalidOperationException("Whip selection window must follow the native ItemCheck reuse reset.");
            // Vanilla clears pending reuse here, after its earlier selection
            // update and before it captures the Item for this entire check.
            code.InsertRange(3, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, Method(nameof(BeforeItemRead))) });
            return code;
        }

        private static IEnumerable<CodeInstruction> HitOutlets(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var apply = AccessTools.DeclaredMethod(typeof(TagEffectStack), nameof(TagEffectStack.TryApplyTagToNPC), new[] { typeof(int), typeof(NPC) });
            var strike = AccessTools.DeclaredMethod(typeof(NPC), nameof(NPC.StrikeNPC), new[] { typeof(int), typeof(float), typeof(int), typeof(bool), typeof(bool), typeof(int) });
            int applied = UniqueCall(code, apply);
            int struck = UniqueCall(code, strike);
            if (applied >= struck) throw new InvalidOperationException("Whip tag and strike outlets are out of order.");

            // Keep the StrikeNPC result on the stack for the original method
            // and other observers. No prefix can turn a rejected hit into one.
            code.InsertRange(struck + 1, new[] {
                new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Call, Method(nameof(AcceptedHit)))
            });
            code.InsertRange(applied + 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Call, Method(nameof(AppliedTag)))
            });
            return code;
        }

        private static int UniqueCall(List<CodeInstruction> code, MethodInfo method)
        {
            int result = -1;
            if (method != null)
                for (int i = 0; i < code.Count; i++)
                    if (code[i].Calls(method))
                    {
                        if (result >= 0) throw new InvalidOperationException("Ambiguous whip outlet: " + method.Name);
                        result = i;
                    }
            if (result < 0) throw new MissingMethodException("Whip native hit outlet");
            return result;
        }

        private static void BeforeItemRead(Player player) { current?.BeforeItemRead(player); }
        private static void AppliedTag(Projectile shot, NPC npc) { current?.AppliedTag(shot, npc); }
        private static void AcceptedHit(int damage, Projectile shot, NPC npc) { current?.AcceptedHit(damage, shot, npc); }
        private static Exception ItemFinal(Player __instance, Exception __exception)
        {
            if (__exception != null) current?.NativeFailure(__instance, __exception);
            return __exception;
        }

        private static void ShotBefore(Player __instance, Item __1, bool __3, out bool __state)
        {
            __state = current?.BeginShot(__instance, __1, __3) ?? false;
        }

        private static Exception ShotFinal(bool __state, Exception __exception)
        {
            current?.EndShot(__state);
            return __exception;
        }

        public void Dispose()
        {
            if (ReferenceEquals(current, Owner)) current = null;
            foreach (var method in patched)
                try { harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id); }
                catch (Exception) { /* Disabled callbacks are already inert. */ }
            patched.Clear();
        }

        private readonly WhipAutoSwitch Owner;
    }
}
