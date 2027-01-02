using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class SocialEquipment
    {
        private delegate void SwapItems(ref Item first, ref Item second);
        private SwapItems swapArmor;
        [ThreadStatic] private static Item rightClickSource;

        private void InstallArmorWear()
        {
            var signature = new[] { typeof(Item[]), typeof(int), typeof(int) };
            swapArmor = AccessTools.MethodDelegate<SwapItems>(AccessTools.DeclaredMethod(typeof(ItemSlot), "SwapClearFavorite",
                new[] { typeof(Item).MakeByRefType(), typeof(Item).MakeByRefType() }));
            Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), nameof(ItemSlot.CanEquipInArmorSlot)),
                transpiler: nameof(AllowMatchingArmor));
            Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), nameof(ItemSlot.RightClick), signature),
                transpiler: nameof(IdentifyRightClick));
            Patch(AccessTools.DeclaredMethod(typeof(ItemSlot), nameof(ItemSlot.SwapEquip), signature),
                transpiler: nameof(ChooseArmorSlot));
        }

        // Both native DualEquipArmor reads follow the head/body/leg check.
        // Leave the table and all accessory comparisons unchanged. Sharing
        // and manual movement use this same native predicate in either direction.
        private static IEnumerable<CodeInstruction> AllowMatchingArmor(IEnumerable<CodeInstruction> source)
        {
            var code = new List<CodeInstruction>(source);
            var table = AccessTools.Field(typeof(ItemID.Sets), nameof(ItemID.Sets.DualEquipArmor));
            int matches = 0;
            for (int i = 0; i < code.Count; i++)
            {
                yield return code[i];
                if (i < 3 || code[i].opcode != OpCodes.Ldelem_U1 || !code[i - 3].LoadsField(table)) continue;
                matches++;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, Local(nameof(CanWearMatchingArmor)));
            }
            if (matches != 2) throw new InvalidOperationException("Missing native dual armor checks.");
        }

        internal static bool CanWearMatchingArmor(bool vanilla, Player player, Item item) =>
            vanilla || !item.vanity && !item.accessory && ArmorEnabled(player);

        // SwapEquip is also called for a mouse item, container and companion.
        // Scope the exception to the native RightClick branch, *after* its
        // release, inventory-action, item-use and slot checks. Keep SwapEquip
        // itself in the chain for favorite tracking and manual gear takeover.
        private static IEnumerable<CodeInstruction> IdentifyRightClick(IEnumerable<CodeInstruction> source)
        {
            var swap = AccessTools.DeclaredMethod(typeof(ItemSlot), nameof(ItemSlot.SwapEquip),
                new[] { typeof(Item[]), typeof(int), typeof(int) });
            int calls = 0;
            foreach (var op in source)
            {
                if (op.Calls(swap))
                {
                    calls++;
                    op.operand = Local(nameof(SwapFromRightClick));
                }
                yield return op;
            }
            if (calls != 1) throw new InvalidOperationException("Missing right-click equipment branch.");
        }

        private static void SwapFromRightClick(Item[] inventory, int context, int slot)
        {
            var previous = rightClickSource;
            rightClickSource = context == 0 && slot >= 0 && slot < 50 ? inventory[slot] : null;
            try { ItemSlot.SwapEquip(inventory, context, slot); }
            finally { rightClickSource = previous; }
        }

        private static IEnumerable<CodeInstruction> ChooseArmorSlot(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var code = new List<CodeInstruction>(source);
            var swap = AccessTools.DeclaredMethod(typeof(ItemSlot), "ArmorSwap");
            int call = code.FindIndex(op => op.Calls(swap));
            // 1.4.6.2 SwapEquip computes the destination context (local 3)
            // from item.vanity, then calls ArmorSwap(out success, out slot).
            // Rejoin at the native success test so animation and achievement
            // both see context 9 and the actual 10..12 destination slot.
            if (call < 8 || call + 2 >= code.Count || code[call - 8].opcode != OpCodes.Stloc_3 ||
                code[call - 2].opcode != OpCodes.Ldloca_S || code[call - 1].opcode != OpCodes.Ldloca_S ||
                code[call + 1].opcode != OpCodes.Stelem_Ref || code[call + 2].opcode != OpCodes.Ldloc_1 ||
                code.FindLastIndex(op => op.Calls(swap)) != call)
                throw new InvalidOperationException("Unexpected armor swap locals or completion.");
            var complete = generator.DefineLabel();
            code[call + 2].labels.Add(complete);
            code.InsertRange(call - 7, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Ldloca_S, code[call - 2].operand),
                new CodeInstruction(OpCodes.Ldloca_S, code[call - 1].operand),
                new CodeInstruction(OpCodes.Ldloca_S, (byte)3),
                new CodeInstruction(OpCodes.Call, Local(nameof(TryWearMatchingArmor))),
                new CodeInstruction(OpCodes.Brtrue, complete)
            });
            return code;
        }

        private static bool TryWearMatchingArmor(Item[] inventory, int context, int slot,
            out bool success, out int targetSlot, ref int targetContext)
        {
            success = false;
            targetSlot = -1;
            var item = rightClickSource;
            if (item == null || context != 0 || !ReferenceEquals(inventory[slot], item) ||
                item.IsAir || item.stack != 1 || item.vanity || item.accessory) return false;
            int part = item.headSlot >= 0 ? 0 : item.bodySlot >= 0 ? 1 : item.legSlot >= 0 ? 2 : -1;
            var player = Main.LocalPlayer;
            if (part < 0 || !ReferenceEquals(inventory, player.inventory) || !ArmorEnabled(player) ||
                player.GetEffectiveArmor(part).type != item.type) return false;

            // A shared matching functional piece is absent from player.armor.
            // Even on refusal, consume this case so vanilla cannot replace
            // that loan or an occupied social slot behind the player's back.
            int destination = part + 10;
            if (!player.armor[destination].IsAir || !player.GetEffectiveArmor(destination).IsAir ||
                !player.IsItemSlotUnlockedAndUsable(destination) ||
                !ItemSlot.CanEquipInArmorSlot(player, item, destination)) return true;
            SoundEngine.PlaySound(7);
            current.swapArmor(ref inventory[slot], ref player.armor[destination]);
            targetSlot = destination;
            targetContext = 9;
            success = true;
            return true;
        }
    }
}
