using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class SocialEquipment
    {
        private readonly Harmony harmony = new Harmony("JueMingR.SocialEquipment");
        private readonly List<MethodBase> methods = new List<MethodBase>();

        internal SocialEquipment(Func<bool> enabled, Func<bool> armorEnabled, Func<bool> loadoutsEnabled)
        {
            this.enabled = enabled;
            this.armorEnabled = armorEnabled;
            this.loadoutsEnabled = loadoutsEnabled;
            try
            {
                if (current != null) throw new InvalidOperationException("Social equipment already installed.");
                prefix = AccessTools.MethodDelegate<Action<Player, Item>>(Native("GrantPrefixBenefits", typeof(Item)));
                armor = AccessTools.MethodDelegate<Action<Player, Item>>(Native("GrantArmorBenefits", typeof(Item)));
                Harmony.ReversePatch(Native("ApplyEquipFunctional", typeof(int), typeof(Item)),
                    new HarmonyMethod(Local(nameof(Functional))), Local(nameof(FunctionalOnly)));
                Patch(Native(nameof(Player.UpdateEquips), typeof(int)), transpiler: nameof(EquipmentStage));
                Patch(Native(nameof(Player.UpdateArmorSets), typeof(int)), transpiler: nameof(SetStage));
                Patch(Native("PackGemStaffFeatures", typeof(int)), postfix: nameof(GemStaff));
                Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), nameof(ItemSlot.MouseHover),
                    new[] { typeof(Item[]), typeof(int), typeof(int) }), postfix: nameof(Hover));
                InstallArmorWear();
                current = this;
                Ready = true;
            }
            catch (Exception error) { Disable(error); Dispose(); }
        }

        private static MethodInfo Native(string name, params Type[] args) =>
            AccessTools.DeclaredMethod(typeof(Player), name, args) ?? throw new MissingMethodException(name);

        private static MethodInfo Local(string name) => AccessTools.DeclaredMethod(typeof(SocialEquipment), name);

        private void Patch(MethodInfo method, string transpiler = null, string postfix = null)
        {
            if (method == null) throw new MissingMethodException(transpiler ?? postfix);
            methods.Add(method);
            harmony.Patch(method, transpiler: transpiler == null ? null : new HarmonyMethod(Local(transpiler)),
                postfix: postfix == null ? null : new HarmonyMethod(Local(postfix)));
        }

        public void Dispose()
        {
            Ready = false;
            if (ReferenceEquals(current, this)) current = null;
            foreach (var method in methods)
            {
                try { harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id); }
                catch (Exception error) { if (Error == null) Error = error; }
            }
            methods.Clear();
        }

        private static IEnumerable<CodeInstruction> EquipmentStage(IEnumerable<CodeInstruction> source)
        {
            int stage = 0;
            foreach (var op in source)
            {
                yield return op;
                if (op.operand is MethodInfo method && method.DeclaringType == typeof(Player))
                {
                    if (method.Name == "GrantArmorBenefits" && stage == 0) stage = 1;
                    if (method.Name == "ApplyEquipFunctional" && stage == 2) stage = 3;
                }
                // This reset separates the native benefit and functional
                // loops. Inserting earlier loses tile range, later misses
                // aggregation (e.g. Mana Flower, Celestial Stone, bobbers).
                if (op.opcode == OpCodes.Stfld && op.operand is FieldInfo field && field.Name == "equippedAnyTileRangeAcc")
                {
                    if (stage != 1) throw new InvalidOperationException("Unexpected equipment reset.");
                    stage = 2;
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, Local(nameof(ApplyEquipment)));
                }
            }
            if (stage != 3) throw new InvalidOperationException("Missing equipment benefit/functional stages.");
        }

        private static IEnumerable<CodeInstruction> SetStage(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            int query = code.FindIndex(op => op.Calls(AccessTools.Method(typeof(ArmorSetBonuses), nameof(ArmorSetBonuses.GetCompleteSet))));
            int cleanup = code.FindIndex(op => op.Calls(Native("UpdateArmorSets_Always_Beetle")));
            if (query < 0 || cleanup <= query + 2 || code[query + 1].opcode != OpCodes.Stloc_0 ||
                code[cleanup - 1].opcode != OpCodes.Ldarg_0)
                throw new InvalidOperationException("Missing native set query or cleanup.");
            // The null-set branch also arrives at this call with Player on
            // the stack. Keep its receiver and native cleanup exactly once.
            code.InsertRange(cleanup, new[] { new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Call, Local(nameof(ApplySet))) });
            return code;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Functional(Player player, int slot, Item item) =>
            throw new InvalidOperationException("Native equipment copy missing.");

        // Rewrite only the private copy. Native visibility storage has ten
        // entries and no corresponding slot for 13..19. Leave all original
        // visibility bits alone, even during nested effects or exceptions.
        private static bool Hidden(bool[] ignored, int slot) => true;
        private static void SkipShader(Player player, int type) { }

        private static void EquipmentBuff(Player player, int type, int time, bool fromNetPvP, Item item)
        {
            // Frozen Shield also grants knockback immunity and team protection.
            // Gate just its shared Ice Barrier renewal, never the whole item.
            if (type != BuffID.IceBarrier || ReferenceEquals(item, current.iceSource))
                player.AddBuff(type, time, fromNetPvP);
        }

        private static IEnumerable<CodeInstruction> FunctionalOnly(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            var visibility = AccessTools.Field(typeof(Player), nameof(Player.hideVisibleAccessory));
            var shader = Native(nameof(Player.ApplyShader), typeof(int));
            var buff = Native(nameof(Player.AddBuff), typeof(int), typeof(int), typeof(bool));
            int reads = 0, shaders = 0, buffs = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].LoadsField(visibility))
                {
                    if (code[i + 1].opcode != OpCodes.Ldarg_1 || code[i + 2].opcode != OpCodes.Ldelem_U1)
                        throw new InvalidOperationException("Unknown accessory visibility lookup.");
                    code[i + 2].opcode = OpCodes.Call;
                    code[i + 2].operand = Local(nameof(Hidden));
                    reads++;
                }
                if (code[i].Calls(shader))
                {
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = Local(nameof(SkipShader));
                    shaders++;
                }
                if (code[i].Calls(buff))
                {
                    code[i].opcode = OpCodes.Ldarg_2;
                    code[i].operand = null;
                    code.Insert(++i, new CodeInstruction(OpCodes.Call, Local(nameof(EquipmentBuff))));
                    buffs++;
                }
            }
            // Skip exactly the local beard growth / recording / playback
            // block. Other myPlayer checks govern real gameplay. The vanilla
            // social pass owns playback, shader and boot/bobber visuals.
            var beard = Native("ApplyWilsonBeard", typeof(Item));
            var music = Native("ApplyMusicBox", typeof(Item));
            var local = AccessTools.Field(typeof(Main), nameof(Main.myPlayer));
            int grow = code.FindIndex(op => op.Calls(beard));
            int play = code.FindIndex(op => op.Calls(music));
            int begin = grow < 0 ? -1 : code.FindLastIndex(grow, op => op.LoadsField(local));
            if (reads != 7 || shaders != 1 || buffs != 2 || begin < 0 || play <= grow || code[begin + 3].opcode != OpCodes.Bne_Un ||
                !code[play + 1].labels.Contains((Label)code[begin + 3].operand))
                throw new InvalidOperationException("Unknown equipment visual or item conversion block.");
            // Keep the branch destination and every incoming label intact.
            for (int i = begin; i <= play; i++)
            {
                code[i].opcode = OpCodes.Nop;
                code[i].operand = null;
            }
            return code;
        }
    }
}
