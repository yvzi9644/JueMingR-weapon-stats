using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;
using Terraria.GameContent;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Items
{
    // Observe only the exact native writers. Do not hook Item.Clone or
    // Item.CanStack globally: both also run for previews and failed checks.
    internal static partial class ItemRetryWrites
    {
        internal static void Install(Harmony harmony)
        {
            InstallReplacements(harmony);
            var paired=new HarmonyMethod(typeof(ItemRetryWrites),nameof(StackWrites));
            foreach(string name in new[]{"QuickStack","Restock","DepositAll","DepositAll_IntoLocalChest",
                "DepositAll_IntoWorldChest","TryPlacingInChest"})
                harmony.Patch(AccessTools.DeclaredMethod(typeof(ChestUI),name),transpiler:paired);
            foreach(string name in new[]{"FillStack","Consolidate"})
                harmony.Patch(AccessTools.DeclaredMethod(typeof(QuickStacking),name),transpiler:paired);
            foreach(string name in new[]{"Sort","RefillItemStack"})
                harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemSorting),name),transpiler:paired);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemSlot),"OverrideLeftClick",
                new[]{typeof(Item[]),typeof(int),typeof(int)}),transpiler:paired);
            var fill=new HarmonyMethod(typeof(ItemRetryWrites),nameof(FillWrites));
            foreach(string name in new[]{"GetItem_FillIntoOccupiedSlot","GetItem_FillIntoOccupiedSlot_VoidBag","FillAmmo"})
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Player),name),transpiler:fill);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Main),"CraftItem_GrantItem"),
                transpiler:new HarmonyMethod(typeof(ItemRetryWrites),nameof(CraftWrite)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(QuickStacking),"SendQuickStackToNearbyChests"),
                transpiler:new HarmonyMethod(typeof(ItemRetryWrites),nameof(NativeLock)));
        }

        // Observe the sender's own lock, before its 5 can receive a reply.
        // A lock created elsewhere or a pre-existing lock is not a request.
        private static IEnumerable<CodeInstruction> NativeLock(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var set=AccessTools.Method(typeof(Player),"LockNetSlot");
            int i=code.FindIndex(c=>c.Calls(set));
            if(i<=0)throw new InvalidOperationException("retry-lock");
            var slot=generator.DeclareLocal(typeof(int));
            code.InsertRange(i,new[]{new CodeInstruction(OpCodes.Dup),new CodeInstruction(OpCodes.Stloc,slot)});
            code.InsertRange(i+3,new[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldloc,slot),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemPendingGuards),nameof(ItemPendingGuards.ObserveNativeLock)))});
            return code;
        }

        private static void Moved(Item source,Item target)
        {
            // Check the weak entry directly. The source can already be at
            // zero here and a live-item query would erase its evidence.
            Handoff(ItemPendingGuards.RetryWorld,source,target);
        }

        private static void QuickStackMoved(Item source,Item target) =>
            Handoff(ItemPendingGuards.QuickStackWorld(source),source,target);

        private static void Handoff(ItemHostObservation world,Item source,Item target)
        {
            if(world==null)return;
            world.Transfer(source,target);
            // Retire only after observing the receiver, before this same
            // now-empty object can be refilled with unrelated goods.
            if(source!=null && source.IsAir)world.Held(source);
        }

        private static void Filled(Player owner,Item source,Item target)
        {
            var world=ItemPendingGuards.RetryWorld;
            if(world!=null && ReferenceEquals(owner,world.SessionPlayer))Handoff(world,source,target);
        }

        // Record the receiver of an original stfld without replacing that
        // store. No shared scratch state, including nested native callbacks.
        private static void CaptureStore(List<CodeInstruction> code,int index,LocalBuilder value,LocalBuilder item)
        {
            var save=new CodeInstruction(OpCodes.Stloc,value);
            save.labels.AddRange(code[index].labels);
            code[index].labels.Clear();
            code.InsertRange(index,new[]{save,new CodeInstruction(OpCodes.Dup),new CodeInstruction(OpCodes.Stloc,item),
                new CodeInstruction(OpCodes.Ldloc,value)});
        }

        // In 1.4.6.2 both directions use adjacent +amount and -amount
        // stack stores, in either order. A zero consolidation moves nothing.
        // Empty-cell transfers swap the original references or store a clone.
        private static IEnumerable<CodeInstruction> StackWrites(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator,MethodBase original)
        {
            var code=instructions.ToList();
            var from=generator.DeclareLocal(typeof(Item));
            var to=generator.DeclareLocal(typeof(Item));
            var count=generator.DeclareLocal(typeof(int));
            var stack=AccessTools.Field(typeof(Item),"stack");
            var clone=AccessTools.Method(typeof(Item),"Clone",Type.EmptyTypes);
            var moved=AccessTools.Method(typeof(ItemRetryWrites),
                original.DeclaringType==typeof(QuickStacking)?nameof(QuickStackMoved):nameof(Moved));
            bool shortcut=original.DeclaringType==typeof(ItemSlot);
            var trash=AccessTools.Field(typeof(Player),"trashItem");
            var reforge=AccessTools.Field(typeof(Main),"reforgeItem");
            int pairs=0,clones=0;
            CodeInstruction amount=null;
            bool adding=false;
            for(int i=2;i<code.Count;i++)
            {
                // OverrideLeftClick commits retrievable copies directly to
                // the trash/reforge fields. A research preview is unrelated.
                if(code[i].Calls(clone) && (shortcut?code[i+1].StoresField(trash) || code[i+1].StoresField(reforge):
                    code[i+1].opcode==OpCodes.Stelem_Ref))
                {
                    code.InsertRange(i,new[]{new CodeInstruction(OpCodes.Dup),new CodeInstruction(OpCodes.Stloc,from)});
                    code.InsertRange(i+3,new[]{new CodeInstruction(OpCodes.Dup),new CodeInstruction(OpCodes.Stloc,to)});
                    code.InsertRange(i+6,new[]{new CodeInstruction(OpCodes.Ldloc,from),new CodeInstruction(OpCodes.Ldloc,to),
                        new CodeInstruction(OpCodes.Call,moved)});
                    i+=8;
                    clones++;
                    continue;
                }
                if(shortcut || !code[i].StoresField(stack))continue;
                bool plus=code[i-1].opcode==OpCodes.Add;
                if(!code[i-2].IsLdloc() || !plus && code[i-1].opcode!=OpCodes.Sub)
                    throw new InvalidOperationException("retry-stack-store:"+original.Name);
                var delta=code[i-2];
                CaptureStore(code,i,count,plus?to:from);
                i+=4;
                if(amount==null){amount=delta;adding=plus;continue;}
                if(plus==adding || amount.opcode!=delta.opcode || !Equals(amount.operand,delta.operand))
                    throw new InvalidOperationException("retry-stack-delta:"+original.Name);
                var skip=generator.DefineLabel();
                code[i+1].labels.Add(skip);
                code.InsertRange(i+1,new[]{new CodeInstruction(delta.opcode,delta.operand),
                    new CodeInstruction(OpCodes.Brfalse,skip),new CodeInstruction(OpCodes.Ldloc,from),
                    new CodeInstruction(OpCodes.Ldloc,to),new CodeInstruction(OpCodes.Call,moved)});
                i+=5;
                pairs++;
                amount=null;
            }
            int expectedClones=original.Name=="DepositAll"?5:shortcut || original.Name=="TryPlacingInChest"?2:
                original.Name.StartsWith("DepositAll_",StringComparison.Ordinal)?1:0;
            int expectedPairs=original.Name=="QuickStack"?2:shortcut || original.Name=="DepositAll"?0:1;
            if(amount!=null || pairs!=expectedPairs || clones!=expectedClones)
                throw new InvalidOperationException("retry-stack-pairs:"+original.Name);
            return code;
        }

        // A successful pickup can return a fresh Air without decrementing
        // the input. Observe the original += and =maxStack, before DoCoins
        // or a throwing logger. The residual Item is argument 3 for inventory,
        // 4 for a void slot and 1 for FillAmmo (including the instance).
        private static IEnumerable<CodeInstruction> FillWrites(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator,MethodBase original)
        {
            var code=instructions.ToList();
            var target=generator.DeclareLocal(typeof(Item));
            var count=generator.DeclareLocal(typeof(int));
            var stack=AccessTools.Field(typeof(Item),"stack");
            int source=original.Name=="FillAmmo"?1:original.Name.EndsWith("_VoidBag",StringComparison.Ordinal)?4:3;
            int writes=0;
            for(int i=1;i<code.Count;i++)
            {
                if(!code[i].StoresField(stack) || code[i-1].opcode==OpCodes.Sub)continue;
                CaptureStore(code,i,count,target);
                i+=4;
                code.InsertRange(i+1,new[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldarg,source),
                    new CodeInstruction(OpCodes.Ldloc,target),new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemRetryWrites),nameof(Filled)))});
                i+=4;
                writes++;
            }
            if(writes!=2)throw new InvalidOperationException("retry-fill:"+original.Name);
            return code;
        }

        private static IEnumerable<CodeInstruction> CraftWrite(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var cursor=AccessTools.Field(typeof(Main),"mouseItem");
            int i=code.FindIndex(c=>c.StoresField(cursor));
            if(i<=0 || code[i-1].opcode!=OpCodes.Ldarg_1)throw new InvalidOperationException("retry-crafted-cursor");
            // This first assignment commits the combined result. Quick
            // crafting can immediately hand that same result to GetItem.
            var prior=generator.DeclareLocal(typeof(Item));
            code.InsertRange(i,new[]{new CodeInstruction(OpCodes.Ldsfld,cursor),new CodeInstruction(OpCodes.Stloc,prior)});
            code.InsertRange(i+3,new[]{new CodeInstruction(OpCodes.Ldloc,prior),new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ItemRetryWrites),nameof(Moved)))});
            return code;
        }
    }
}
