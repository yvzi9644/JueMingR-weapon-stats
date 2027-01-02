using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;
using Terraria.GameContent;
using Terraria.UI;

namespace JueMingR.TerrariaHost.ChestFavorites
{
    // Restrict native slot selection. Keep the original references, transfers,
    // feedback, source tracking and network receipts, including partial fills.
    internal static class FavoriteTransferHooks
    {
        internal static void Install(Harmony harmony)
        {
            void Patch(Type type,string name,string handler,params Type[] args)
            {
                var method=AccessTools.DeclaredMethod(type,name,args.Length==0?null:args);
                if(method==null)throw new MissingMethodException(type.FullName,name);
                harmony.Patch(method,transpiler:new HarmonyMethod(typeof(FavoriteTransferHooks),handler));
            }
            Patch(typeof(ItemSorting),"SortInventory",nameof(SortContainer),typeof(Chest),typeof(bool),typeof(bool));
            Patch(typeof(ChestUI),"LootAll",nameof(OpenSlots));
            Patch(typeof(ChestUI),"Restock",nameof(OpenSlots));
            Patch(typeof(ChestUI),"DepositAll",nameof(OpenSlots));
            Patch(typeof(ChestUI),"DepositAll_IntoWorldChest",nameof(DepositStacks));
            Patch(typeof(ChestUI),"DepositAll_IntoLocalChest",nameof(DepositStacks));
            Patch(typeof(ChestUI),"QuickStack",nameof(OpenStack),typeof(bool));
            Patch(typeof(QuickStacking),"BuildDestinationMetricsAndStackItems",nameof(Nearby));
            Patch(typeof(Wiring),"TryToPutItemInChest",nameof(Hopper));
        }

        private static MethodInfo Method(string name) => AccessTools.DeclaredMethod(typeof(FavoriteTransferHooks),name);
        private static SlotLayout Layout(Chest chest) => Main.netMode!=2 && FavoriteSlots.Enabled && chest!=null ?
            FavoriteSlots.For(chest) : default;
        private static SlotLayout OpenLayout() => Main.netMode!=2 && FavoriteSlots.Enabled ?
            Layout(Main.LocalPlayer.GetCurrentContainer()) : default;
        private static bool Marked(SlotLayout layout,int slot) => layout.IsMarked(slot);

        // DepositAll resumes its ordinary pass for any remaining currency
        // in pack slots 10..49, including when MoveCoins found no seed coin.
        private static bool SkipDeposit(SlotLayout layout,int slot,Item source)
        {
            if(!layout.HasMarks)return false;
            var player=Main.LocalPlayer;
            if(player.chest==-2 && source.IsACoin)
                return slot!=FavoriteCoinSlots.SeedTarget(player.bank.item,source.type,layout);
            return layout.IsMarked(slot);
        }

        private static int[] Exclusions(int[] ignored,Chest chest)
        {
            var layout=Layout(chest);
            if(!layout.HasMarks)return ignored;
            var indices=new List<int>(ignored);
            for(int i=0;i<chest.maxItems;i++)
                if(layout.IsMarked(i))indices.Add(i);
            return indices.ToArray();
        }

        // Inject only at the chest overload's call to Sort. Its ignoreSlots
        // already covers consolidation, collection and reuse of empty slots.
        private static IEnumerable<CodeInstruction> SortContainer(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            var sort=AccessTools.DeclaredMethod(typeof(ItemSorting),"Sort",new[]{typeof(bool),typeof(Item[]),typeof(int[])});
            int at=code.FindIndex(c=>c.Calls(sort));
            if(at<0 || code.FindLastIndex(c=>c.Calls(sort))!=at)throw new InvalidOperationException("favorite-container-sort");
            code.InsertRange(at,new[]{new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Call,Method(nameof(Exclusions)))});
            return code;
        }

        private static CodeInstruction Load(CodeInstruction instruction) => new CodeInstruction(instruction.opcode,instruction.operand);
        private static bool Branch(CodeInstruction instruction,OpCode full,OpCode shortForm) =>
            instruction.opcode==full || instruction.opcode==shortForm;

        // Each native loop already has a branch to the next slot. Reuse
        // that target after its eligibility check, before GetItem, ammo swaps
        // or cloning a deposit. Leave the actual transfer instructions intact.
        private static IEnumerable<CodeInstruction> OpenSlots(IEnumerable<CodeInstruction> instructions,ILGenerator generator,MethodBase original)
        {
            var code=instructions.ToList();
            var layout=generator.DeclareLocal(typeof(SlotLayout));
            bool loot=original.Name=="LootAll",restock=original.Name=="Restock";
            var field=AccessTools.Field(typeof(Item),loot?"type":"stack");
            var inventory=AccessTools.Field(typeof(Player),"inventory");
            var items=AccessTools.Field(typeof(Chest),"item");
            int source=-1;
            if(!loot && !restock)
            {
                for(int i=1;i<code.Count-2;i++)
                    if(code[i].LoadsField(inventory) && code[i-1].IsLdloc() && code[i+1].IsLdloc() && code[i+2].opcode==OpCodes.Ldelem_Ref)
                    {source=i;break;}
                if(source<0)throw new InvalidOperationException("favorite-deposit-source");
            }
            int found=0;
            for(int i=code.Count-3;i>=3;i--)
            {
                if(!code[i].LoadsField(field) || code[i-1].opcode!=OpCodes.Ldelem_Ref || !code[i-2].IsLdloc())continue;
                if(!restock && !code[i-3].LoadsField(items))continue;
                int branch=i+(loot || restock?2:1);
                if(loot && !(code[i+1].LoadsConstant(0) && Branch(code[branch],OpCodes.Ble,OpCodes.Ble_S)))continue;
                if(restock && !(code[i+1].LoadsConstant(1) && Branch(code[branch],OpCodes.Blt,OpCodes.Blt_S)))continue;
                if(!loot && !restock && !Branch(code[branch],OpCodes.Brtrue,OpCodes.Brtrue_S))continue;
                var guard=new List<CodeInstruction>{new CodeInstruction(OpCodes.Ldloc,layout),Load(code[i-2])};
                if(source>=0)
                {
                    guard.Add(Load(code[source-1]));guard.Add(Load(code[source]));
                    guard.Add(Load(code[source+1]));guard.Add(Load(code[source+2]));
                }
                guard.Add(new CodeInstruction(OpCodes.Call,Method(source>=0?nameof(SkipDeposit):nameof(Marked))));
                guard.Add(new CodeInstruction(OpCodes.Brtrue,code[branch].operand));
                code.InsertRange(branch+1,guard);
                found++;
            }
            if(found!=(restock?1:5))throw new InvalidOperationException("favorite-open-slots-"+original.Name+"-"+found);
            code.InsertRange(0,new[]{new CodeInstruction(OpCodes.Call,Method(nameof(OpenLayout))),new CodeInstruction(OpCodes.Stloc,layout)});
            return code;
        }

        // CanStack checks only type and prefix. A depleted item can still
        // retain both, so it must not turn a reserved blank into a stack.
        private static bool ReservedBlank(Chest chest,int slot) =>
            chest.item[slot].IsAir && Layout(chest).IsMarked(slot);
        private static IEnumerable<CodeInstruction> DepositStacks(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            var match=AccessTools.DeclaredMethod(typeof(Item),"CanStack",new[]{typeof(Item),typeof(Item)});
            int at=code.FindIndex(c=>c.Calls(match));
            if(at<4 || code.FindLastIndex(c=>c.Calls(match))!=at || code[at-4].opcode!=OpCodes.Ldarg_1 ||
                !code[at-2].IsLdloc() || !Branch(code[at+1],OpCodes.Brfalse,OpCodes.Brfalse_S))
                throw new InvalidOperationException("favorite-deposit-merge");
            code.InsertRange(at+2,new[]{new CodeInstruction(OpCodes.Ldarg_1),Load(code[at-2]),
                new CodeInstruction(OpCodes.Call,Method(nameof(ReservedBlank))),new CodeInstruction(OpCodes.Brtrue,code[at+1].operand)});
            return code;
        }

        private static void AddEmpty(List<int> slots,int index,SlotLayout layout)
        {
            if(!Marked(layout,index))slots.Add(index);
        }

        // Open QuickStack builds distinct occupied and free lists. Both
        // type==0 and stack<=0 join at the same free-list Add call.
        private static IEnumerable<CodeInstruction> OpenStack(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var add=AccessTools.DeclaredMethod(typeof(List<int>),"Add");
            var layout=generator.DeclareLocal(typeof(SlotLayout));
            int found=0;
            for(int i=5;i<code.Count;i++)
            {
                if(!code[i].Calls(add) || !code[i-1].IsLdloc() || !code[i-2].IsLdloc() ||
                    !Branch(code[i-3],OpCodes.Bgt,OpCodes.Bgt_S) || !code[i-4].LoadsConstant(0) ||
                    !code[i-5].LoadsField(AccessTools.Field(typeof(Item),"stack")))continue;
                code[i].opcode=OpCodes.Call;code[i].operand=Method(nameof(AddEmpty));
                code.Insert(i++,new CodeInstruction(OpCodes.Ldloc,layout));
                found++;
            }
            if(found!=1)throw new InvalidOperationException("favorite-open-stack");
            code.InsertRange(0,new[]{new CodeInstruction(OpCodes.Call,Method(nameof(OpenLayout))),new CodeInstruction(OpCodes.Stloc,layout)});
            return code;
        }

        // DestinationHelper is pooled. Read its actual PositionedChest once
        // per destination, including unopened banks, player and AI deposits.
        // Native client requests still let the server choose the final slot.
        private static IEnumerable<CodeInstruction> Nearby(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var helper=AccessTools.Inner(typeof(QuickStacking),"DestinationHelper");
            var add=AccessTools.DeclaredMethod(helper,"AddFreeSlot");
            int at=code.FindIndex(c=>c.Calls(add));
            if(at<2 || code.FindLastIndex(c=>c.Calls(add))!=at || !code[at-1].IsLdloc() ||
                !Branch(code[at+1],OpCodes.Br,OpCodes.Br_S))throw new InvalidOperationException("favorite-nearby-stack");
            var layout=generator.DeclareLocal(typeof(SlotLayout));
            code.InsertRange(at-2,new[]{new CodeInstruction(OpCodes.Ldloc,layout),Load(code[at-1]),
                new CodeInstruction(OpCodes.Call,Method(nameof(Marked))),new CodeInstruction(OpCodes.Brtrue,code[at+1].operand)});
            code.InsertRange(0,new[]{new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldfld,AccessTools.Field(helper,"_chest")),
                new CodeInstruction(OpCodes.Ldfld,AccessTools.Field(typeof(PositionedChest),"chest")),
                new CodeInstruction(OpCodes.Call,Method(nameof(Layout))),new CodeInstruction(OpCodes.Stloc,layout)});
            return code;
        }

        // The coin branch has its own accounting. Both native ordinary
        // passes can encounter a zero-stack item with a residual type.
        private static IEnumerable<CodeInstruction> Hopper(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();
            var layout=generator.DeclareLocal(typeof(SlotLayout));
            foreach(string pass in new[]{"TryAddingToStack","TryAddingToEmptySlot"})
            {
                var insert=AccessTools.DeclaredMethod(typeof(Wiring),pass);
                int at=code.FindIndex(c=>c.Calls(insert));
                if(at<5 || code.FindLastIndex(c=>c.Calls(insert))!=at || code[at-5].opcode!=OpCodes.Ldarg_0 ||
                    code[at-1].opcode!=OpCodes.Ldelema || !code[at-2].IsLdloc() ||
                    !Branch(code[at+1],OpCodes.Brfalse,OpCodes.Brfalse_S))throw new InvalidOperationException("favorite-hopper");
                var start=new CodeInstruction(OpCodes.Ldloc,layout);
                start.labels.AddRange(code[at-5].labels);code[at-5].labels.Clear();
                code.InsertRange(at-5,new[]{start,new CodeInstruction(OpCodes.Ldarg_1),Load(code[at-2]),
                    new CodeInstruction(OpCodes.Call,Method(nameof(HopperBlank))),new CodeInstruction(OpCodes.Brtrue,code[at+1].operand)});
            }
            code.InsertRange(0,new[]{new CodeInstruction(OpCodes.Ldarg_1),new CodeInstruction(OpCodes.Call,Method(nameof(HopperLayout))),
                new CodeInstruction(OpCodes.Stloc,layout)});
            return code;
        }

        private static SlotLayout HopperLayout(Chest chest) => Main.netMode==0 ? Layout(chest) : default;
        private static bool HopperBlank(SlotLayout layout,Chest chest,int slot) => layout.IsMarked(slot) && chest.item[slot].IsAir;
    }
}
