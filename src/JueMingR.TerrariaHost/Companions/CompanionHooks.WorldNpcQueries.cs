using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Companions
{
    internal static partial class CompanionHooks
    {
        private static void InstallWorldNpcQueries()
        {
            // Only native, read-only boolean queries. Never admit an NPC,
            // slot or hit target from the primary client into the actor view.
            Patch(typeof(NPC), nameof(NPC.AnyNPCs), transpiler: nameof(WorldNpcReads));
            Patch(typeof(NPC), nameof(NPC.AnyDanger), transpiler: nameof(WorldNpcReads));
            Patch(typeof(NPC), nameof(NPC.AnyoneNearCultists), transpiler: nameof(WorldNpcReads));
            Patch(typeof(NPC), nameof(NPC.CanReleaseNPCs), transpiler: nameof(WorldNpcReads));
            Patch(typeof(Player), nameof(Player.SummonItemCheck), transpiler: nameof(WorldNpcReads));
            Patch(typeof(Player), "AnyBossHindersRespawnTime", transpiler: nameof(WorldNpcReads));
            Patch(typeof(TeleportPylonsSystem), nameof(TeleportPylonsSystem.DoesPositionHaveEnoughNPCs), transpiler: nameof(WorldNpcReads));
        }

        // Select once per predicate. Keep the original scan, thresholds,
        // event flags and early exits, without writing or copying Main.npc.
        private static IEnumerable<CodeInstruction> WorldNpcReads(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            var table = AccessTools.Field(typeof(Main), nameof(Main.npc));
            var max = AccessTools.Field(typeof(Main), nameof(Main.maxNPCs));
            bool presence = original.Name == nameof(NPC.AnyNPCs) || original.Name == nameof(NPC.AnyDanger)
                || original.Name == nameof(Player.SummonItemCheck) || original.Name == "AnyBossHindersRespawnTime";
            var history = AccessTools.Field(typeof(NPC), nameof(NPC.interactedWithPlayerLocally));
            var find = AccessTools.Method(typeof(NPC), nameof(NPC.FindFirstNPC));
            var code = new List<CodeInstruction>(instructions);
            var owner = generator.DeclareLocal(typeof(WorldNpcQuery));
            yield return CodeInstruction.Call(typeof(CompanionHooks), nameof(BeginWorldQuery));
            yield return new CodeInstruction(OpCodes.Stloc, owner);
            bool slot = false, lookup = false, hit = false, bound = false;
            for (int i = 0; i < code.Count; i++)
            {
                var c = code[i];
                if (c.LoadsField(table))
                {
                    if (i + 2 >= code.Count || code[i + 2].opcode != OpCodes.Ldelem_Ref)
                        throw new InvalidOperationException("Companion world NPC slot layout changed: " + original);
                    c.opcode = OpCodes.Ldloca;
                    c.operand = owner;
                    code[i + 2].opcode = OpCodes.Call;
                    code[i + 2].operand = AccessTools.Method(typeof(CompanionHooks), nameof(WorldSlot));
                    slot = true;
                }
                else if (presence && c.LoadsField(max))
                {
                    c.opcode = OpCodes.Ldloca;
                    c.operand = owner;
                    yield return c;
                    c = new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(WorldNpcQuery), nameof(WorldNpcQuery.Limit)));
                    bound = true;
                }
                else if (c.Calls(find) || c.LoadsField(history))
                {
                    // The cultist check uses its lookup only for the next
                    // WorldSlot read. No extended index escapes the predicate.
                    bool first = c.Calls(find);
                    lookup |= first;
                    hit |= !first;
                    c.opcode = OpCodes.Ldloc;
                    c.operand = owner;
                    yield return c;
                    c = CodeInstruction.Call(typeof(CompanionHooks), first ? nameof(WorldFirstNpc) : nameof(LocalBossInteraction));
                }
                yield return c;
            }
            if (!slot || bound != presence || lookup != (original.Name == nameof(NPC.AnyoneNearCultists)) || hit != (original.Name == "AnyBossHindersRespawnTime"))
                throw new InvalidOperationException("Companion world NPC predicate changed: " + original);
        }

        private struct WorldNpcQuery
        {
            internal HostCompanions Owner;
            internal int Limit;
        }

        private static WorldNpcQuery BeginWorldQuery() => new WorldNpcQuery
        {
            Owner = host?.InNpcObservation == true ? host : null,
            Limit = Main.maxNPCs
        };

        private static NPC WorldSlot(ref WorldNpcQuery query, int slot) =>
            query.Owner == null ? Main.npc[slot] : query.Owner.WorldNpcAt(slot, ref query.Limit);

        private static int WorldFirstNpc(int type, WorldNpcQuery query)
        {
            if (query.Owner == null) return NPC.FindFirstNPC(type);
            for (int i = 0; i < query.Limit; i++)
            {
                var npc = WorldSlot(ref query, i);
                if (npc.active && npc.type == type) return i;
            }
            return -1;
        }

        // Respawn uses world distance but never the human's local hit flag.
        private static bool LocalBossInteraction(NPC npc, WorldNpcQuery query)
        {
            if (query.Owner == null) return npc.interactedWithPlayerLocally;
            var local = Main.npc[npc.whoAmI];
            return local.active && local.generation == npc.generation && local.type == npc.type && local.interactedWithPlayerLocally;
        }
    }
}
