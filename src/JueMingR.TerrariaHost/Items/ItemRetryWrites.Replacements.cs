using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;

namespace JueMingR.TerrariaHost.Items
{
    internal static partial class ItemRetryWrites
    {
        private static void InstallReplacements(Harmony harmony)
        {
            var type=typeof(ItemRetryWrites);
            // Keep coin lineage through change, recursive carry, and vanilla
            // rejection backups. Special manual detours (drops, slot 58 and
            // equipment clones) are outside automatic retry tracking.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Player),"DoCoins"),transpiler:new HarmonyMethod(type,nameof(Carry)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Player),"SellItem"),transpiler:new HarmonyMethod(type,nameof(SaleBackup)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Player),"TryPurchasing"),
                transpiler:new HarmonyMethod(type,nameof(Purchase)));
        }

        // Carry can run inside an automatic sale. Follow the actual increment
        // before recursion, then retire the spent reference before SellItem
        // refills it. Net wallet deltas cannot identify that second credit.
        private static void Carried(Player p,int slot,Item receiver)
        {
            var world=ItemPendingGuards.MoneyWorld(p);
            if(world!=null)Handoff(world,p.inventory[slot],receiver??p.inventory[slot]);
        }

        private static IEnumerable<CodeInstruction> Carry(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var receiver=generator.DeclareLocal(typeof(Item));
            var amount=generator.DeclareLocal(typeof(int));
            var stack=AccessTools.Field(typeof(Item),"stack");
            var observe=AccessTools.Method(typeof(ItemRetryWrites),nameof(Carried));
            int writes=0,edges=0;
            for(int i=1;i<code.Count;i++)
            {
                if(code[i].StoresField(stack))
                {
                    if(code[i-1].opcode!=OpCodes.Add)throw new InvalidOperationException("carry-delta");
                    CaptureStore(code,i,amount,receiver);i+=4;writes++;
                }
                if(!(code[i].operand is MethodInfo call) || call.DeclaringType!=typeof(Item) ||
                    call.Name!="SetDefaults" && call.Name!="TurnToAir")continue;
                code.InsertRange(i+1,new[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldarg_1),
                    call.Name=="SetDefaults"?new CodeInstruction(OpCodes.Ldnull):new CodeInstruction(OpCodes.Ldloc,receiver),
                    new CodeInstruction(OpCodes.Call,observe)});
                i+=4;edges++;
            }
            if(writes!=1 || edges!=2)throw new InvalidOperationException("carry-sites");
            return code;
        }

        private static Item BackedUp(Item source,Item copy,Player p)
        {
            if(copy.IsACoin)ItemPendingGuards.MoneyWorld(p)?.Transfer(source,copy);
            return copy;
        }

        // These 58 temporary clones become real inventory only on rejection.
        // Tracking a disputed coin here protects rollback even if the original
        // object has already been cleared and refilled by the same sale.
        private static IEnumerable<CodeInstruction> SaleBackup(IEnumerable<CodeInstruction> instructions)
        {
            int sites=0;
            var clone=AccessTools.Method(typeof(Item),"Clone",Type.EmptyTypes);
            foreach(var op in instructions)
            {
                if(!op.Calls(clone)){yield return op;continue;}
                yield return new CodeInstruction(OpCodes.Dup);
                yield return op;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemRetryWrites),nameof(BackedUp)));
                sites++;
            }
            if(sites!=1)throw new InvalidOperationException("sale-backup");
        }

        private static Item PaymentCopy(Item from,Item copy)
        {
            // Backups are private to TryPurchasing. A veto reaches the bag
            // through them only if native rollback actually writes a copy.
            if(!copy.IsAir)Moved(from,copy);
            return copy;
        }

        private static void PaymentExhausted(Item item)
        {
            if(item.IsAir)ItemPendingGuards.RetryWorld?.Held(item);
        }

        // The first SetDefaults(0) spends a stack outright. Each of the
        // other two break-coin branches writes --source.stack, optionally
        // clears that object, then credits the selected empty with 100.
        // Read those actual writers, not an allocation of the net wallet delta.
        private static IEnumerable<CodeInstruction> Purchase(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var clone=AccessTools.Method(typeof(Item),"Clone",Type.EmptyTypes);
            var stack=AccessTools.Field(typeof(Item),"stack");
            var donor=generator.DeclareLocal(typeof(Item));
            var change=generator.DeclareLocal(typeof(Item));
            var amount=generator.DeclareLocal(typeof(int));
            var retire=AccessTools.Method(typeof(ItemRetryWrites),nameof(PaymentExhausted));
            int clear=0,copies=0,charges=0,credits=0;
            for(int i=0;i<code.Count;i++)
            {
                if(code[i].Calls(clone))
                {
                    code.Insert(i,new CodeInstruction(OpCodes.Dup));
                    code.Insert(i+2,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemRetryWrites),nameof(PaymentCopy))));
                    i+=2;copies++;
                }
                else if(code[i].operand is MethodInfo call && call.DeclaringType==typeof(Item) && call.Name=="SetDefaults" &&
                    code[i-1].opcode==OpCodes.Ldnull && code[i-2].LoadsConstant(0) && ++clear==1)
                {
                    code.Insert(i-2,new CodeInstruction(OpCodes.Dup));
                    code.Insert(i+2,new CodeInstruction(OpCodes.Call,retire));
                    i+=2;
                }
                else if(code[i].StoresField(stack))
                {
                    bool credit=code[i-1].LoadsConstant(100);
                    CaptureStore(code,i,amount,credit?change:donor);
                    i+=4;
                    if(!credit){charges++;continue;}
                    code.InsertRange(i+1,new[]{new CodeInstruction(OpCodes.Ldloc,donor),new CodeInstruction(OpCodes.Ldloc,change),
                        new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemRetryWrites),nameof(Moved))),
                        new CodeInstruction(OpCodes.Ldloc,donor),new CodeInstruction(OpCodes.Call,retire)});
                    i+=5;credits++;
                }
            }
            if(clear!=3 || copies!=4 || charges!=3 || credits!=2)
                throw new InvalidOperationException($"payment-stores {clear}/{copies}/{charges}/{credits}");
            return code;
        }
    }
}
