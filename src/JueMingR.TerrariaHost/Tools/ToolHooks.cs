using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Reflection;
using HarmonyLib;
using JueMingR.TerrariaHost.Companions;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Tools
{
    internal static class ToolHooks
    {
        private static HostTools host;
        private static readonly Harmony harmony=new Harmony("JueMingR.Tools");
        private struct NativeMiningScope {internal Player Player;internal Item Item;internal int X,Y;}
        private static NativeMiningScope miningScope;
        private static bool manualBuffered;
        private static Player deferredSync;
        private static bool instrumentSync;
        private static uint deferredSyncStep;
        private static long deferredSyncSession;
        internal static void EndCombatFrame(){deferredSync=null;}
        internal static void Install(HostTools value)
        {
            host=value;manualBuffered=false;deferredSync=null;
            harmony.CreateReversePatcher(typeof(Player).GetMethod("TrySyncingInput",BindingFlags.Instance|BindingFlags.NonPublic),new HarmonyMethod(typeof(ToolHooks).GetMethod(nameof(NativeSync),BindingFlags.Static|BindingFlags.NonPublic))).Patch();
            Patch(typeof(Player),"PickItemSelectionOverride",new[]{typeof(int).MakeByRefType()},null,nameof(Pick));
            Patch(typeof(Player),"TrySyncingInput",Type.EmptyTypes,nameof(Sync));
            Patch(typeof(Terraria.GameContent.SmartCursorHelper),"SmartCursorLookup",new[]{typeof(Player)},nameof(TargetBefore),nameof(TargetAfter),nameof(TargetFinal));
            Patch(typeof(Player),"Update",new[]{typeof(int)},null,nameof(PlayerUpdateAfter),nameof(PlayerUpdateFinal));
            Patch(typeof(Player),"LookForTileInteractions",Type.EmptyTypes,null,nameof(Interactions),nameof(InteractionsFinal));
            Patch(typeof(Player),"ItemCheck",Type.EmptyTypes,nameof(Before),nameof(After),nameof(Final));
            Patch(typeof(Player),"ItemCheck_Shoot",new[]{typeof(int),typeof(Item),typeof(int),typeof(bool)},nameof(ShotBefore),nameof(ShotAfter),nameof(ShotFinal));
            Patch(typeof(Player),"ItemCheck_CheckCanUse_Inner",new[]{typeof(Item),typeof(bool)},nameof(PlacementCheckBefore),nameof(PlacementCheckAfter),nameof(PlacementCheckFinal));
            Patch(typeof(Player),"ItemCheck_StartActualUse",new[]{typeof(Item)},null,nameof(Started));
            Patch(typeof(Player),"ItemCheck_AutoReuseLogic",new[]{typeof(Item)},null,nameof(AfterReuse));
            Patch(typeof(Player),"DropItems",new[]{typeof(bool)},nameof(Boundary),null,nameof(DeathFinal));
            Patch(typeof(Player),"KillMe",new[]{typeof(Terraria.DataStructures.PlayerDeathReason),typeof(double),typeof(int),typeof(bool)},nameof(DeathBefore),null,nameof(DeathFinal));
            Patch(typeof(Player),"dropItemCheck",Type.EmptyTypes,nameof(CursorSyncBefore),null,nameof(CursorSyncFinal));
            Patch(typeof(Player),"ToggleInv",Type.EmptyTypes,nameof(InventoryToggle));
            Patch(typeof(Player),"OpenInventory",new[]{typeof(bool)},nameof(InventoryOpen));
            Patch(typeof(Main),"DrawInterface",new[]{typeof(Microsoft.Xna.Framework.GameTime)},nameof(InterfaceBefore),nameof(InterfaceAfter),nameof(InterfaceFinal));
            Patch(typeof(Terraria.UI.ItemSlot),"Draw",new[]{typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch),typeof(Item[]),
                typeof(int),typeof(int),typeof(Microsoft.Xna.Framework.Vector2),typeof(Microsoft.Xna.Framework.Color)},nameof(RecordSlot));
            Patch(typeof(Main),"get_MouseDisplayItem",Type.EmptyTypes,null,nameof(MouseDisplay));
            harmony.Patch(AccessTools.Method(typeof(Main),"GUIHotbarDrawInner"),
                transpiler:new HarmonyMethod(typeof(ToolHooks),nameof(ConstructionHotbarPresentation)));
            Patch(typeof(Player),"PickTile",new[]{typeof(int),typeof(int),typeof(int),typeof(int)},nameof(BeforePick),nameof(AfterPick));
            Patch(typeof(Player),"PlaceThing_Tiles",new[]{typeof(bool)},nameof(BeforePlant),nameof(AfterPlant),nameof(FinalPlant));
            Patch(typeof(Player),"PlaceThing_TryReplacingTiles",new[]{typeof(bool)},nameof(BeforeTileReplacement));
            Patch(typeof(Player),"PlaceThing_Walls",Type.EmptyTypes,nameof(BeforeWall));
            Patch(typeof(Player),"PlaceThing_Tiles_PlaceIt",new[]{typeof(bool),typeof(TileObject),typeof(int)},nameof(BeforeTileChoice));
            Patch(typeof(Player),"PlaceThing_Tiles_BlockPlacementForAssortedThings",new[]{typeof(bool)},nameof(BeforeBuildPreparation),nameof(AfterBuildPreparation),nameof(FinalBuildPreparation));
            Patch(typeof(Player),"ItemCheck_CatchCritters",new[]{typeof(Item),typeof(Microsoft.Xna.Framework.Rectangle)},nameof(Catch));
            Patch(typeof(Player),"ItemCheck_UseMiningTools",new[]{typeof(Item)},nameof(Mine));
            Patch(typeof(Player),"ItemCheck_CutTiles",new[]{typeof(Item),typeof(Microsoft.Xna.Framework.Rectangle),typeof(bool[]),typeof(bool)},nameof(BeforeConstructionSweep));
            Patch(typeof(Player),"TryReplantingTree",Type.EmptyTypes,nameof(AllowReplant));
            Patch(typeof(Player),"ItemCheck_UseMiningTools_TryPoundingTile",new[]{typeof(Item),typeof(int),typeof(bool).MakeByRefType(),typeof(int),typeof(int)},nameof(BeforePound));
            Patch(typeof(Player),"ItemCheck_UseMiningTools_TryHittingWall",new[]{typeof(Item),typeof(int),typeof(int)},nameof(BeforeHitWall));
            Patch(typeof(Player),"PlaceThing_Paintbrush",Type.EmptyTypes,nameof(BeforeBrush));
            Patch(typeof(Player),"PlaceThing_PaintRoller",Type.EmptyTypes,nameof(BeforeRoller));
            Patch(typeof(Player),"PlaceThing_XMasTreeTops",Type.EmptyTypes,nameof(BeforeChristmasTreeOrnament));
            Patch(typeof(Player),"PlaceThing_PaintScraper_TryScraping",new[]{typeof(int),typeof(int)},nameof(BeforeScrape));
            Patch(typeof(Player),"PlaceThing_PaintScraper_LongMoss",new[]{typeof(int),typeof(int)},nameof(BeforeScrapeMoss));
            Patch(typeof(Player),"TryPainting",new[]{typeof(int),typeof(int),typeof(bool),typeof(bool)},nameof(BeforePainting));
            Patch(typeof(Player),"ApplyPaint",new[]{typeof(int),typeof(int),typeof(bool),typeof(bool),typeof(Item)},nameof(BeforeApplyPaint));
            Patch(typeof(Player),"ApplyCoating",new[]{typeof(int),typeof(int),typeof(bool),typeof(bool),typeof(Item)},nameof(BeforeApplyCoating));
            Patch(typeof(Player),"ItemCheck_UseWiringTools",new[]{typeof(Item)},nameof(BeforeWiring),nameof(AfterWiring),nameof(FinalWiring));
            Patch(typeof(Player),"ItemCheck_UseMiningTools_ActuallyUseMiningTool",new[]{typeof(Item),typeof(bool).MakeByRefType(),typeof(int),typeof(int)},nameof(MiningEnter),nameof(MiningLeave),nameof(MiningFinal));
            // This is the actual local birth outlet, after vanilla finalized
            // the new body. A postfix on the tiny TryUpdateChannel forwarding
            // method is not sufficient evidence that its factory caller will
            // notify us in an already-running native client.
            var projectileFactory=typeof(Projectile).GetMethod("NewProjectile",BindingFlags.Static|BindingFlags.Public,null,
                new[]{typeof(IEntitySource),typeof(float),typeof(float),typeof(float),typeof(float),typeof(int),typeof(int),typeof(float),typeof(int),typeof(float),typeof(float),typeof(float),typeof(NewProjectileModifier)},null);
            if(projectileFactory?.GetMethodBody()==null)throw new MissingMethodException("tools-abi:NewProjectile scalar");
            harmony.Patch(projectileFactory,transpiler:new HarmonyMethod(typeof(ToolHooks),nameof(ProjectileBirthOutlet)));
            Patch(typeof(Projectile),"AI",Type.EmptyTypes,nameof(ProjectileBefore),nameof(ProjectileAfter),nameof(ProjectileFinal));
            Patch(typeof(Projectile),"Kill",Type.EmptyTypes,nameof(KillBefore),nameof(KillAfter),nameof(KillFinal));
            Patch(typeof(Projectile),"Damage",Type.EmptyTypes,nameof(DamageBefore),nameof(ShotAfter),nameof(ShotFinal));
            Patch(typeof(Main),"UpdateWorld_Projectiles",Type.EmptyTypes,nameof(BeforeProjectileWorld),nameof(AfterProjectileWorld),nameof(FinalProjectileWorld));
            harmony.Patch(AccessTools.Method(typeof(Main),"DoDraw",new[]{typeof(Microsoft.Xna.Framework.GameTime)}),
                transpiler:new HarmonyMethod(typeof(ToolHooks),nameof(ConstructionInputTail)),
                finalizer:new HarmonyMethod(typeof(ToolHooks),nameof(ConstructionDrawFinal)));
            var selection=typeof(Player).GetNestedType("SelectedItemState",BindingFlags.Public|BindingFlags.NonPublic);
            if(selection==null)throw new MissingMemberException("SelectedItemState");
            Patch(selection,"Select",new[]{typeof(int)},nameof(Select));
            Patch(selection,"Update",Type.EmptyTypes,nameof(SelectionUpdate),nameof(SelectionAfter));
            InstallFoxsparks();
        }
        private static void Patch(Type type,string name,Type[] args,string prefix=null,string postfix=null,string finalizer=null)
        {
            var m=type.GetMethod(name,BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic,null,args,null);
            if(m==null || m.GetMethodBody()==null)throw new MissingMethodException("tools-abi:"+name);
            StartupHooks.Patch(harmony,m,Hook(prefix),Hook(postfix),null,Hook(finalizer));
        }
        private static HarmonyMethod Hook(string name){return name==null?null:new HarmonyMethod(typeof(ToolHooks).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic));}
        private static IEnumerable<CodeInstruction> ProjectileBirthOutlet(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();var native=AccessTools.Method(typeof(Player),"TryUpdateChannel",new[]{typeof(Projectile)});
            var bridge=AccessTools.Method(typeof(ToolHooks),nameof(NativeChannelAndBirth));int matches=0;
            for(int i=0;i<code.Count;i++)if(code[i].Calls(native))
            {
                // Keep labels on the first instruction. Forward the factory
                // source alongside its actual Player and finalized Projectile
                // so a harp observer cannot adopt another producer's note.
                code[i].opcode=OpCodes.Ldarg_0;code[i].operand=null;
                code.Insert(++i,new CodeInstruction(OpCodes.Call,bridge));matches++;
            }
            if(matches!=1)throw new InvalidOperationException("tools-abi:NewProjectile channel outlet must be unique");
            return code;
        }
        private static void NativeChannelAndBirth(Player player,Projectile projectile,IEntitySource source)
        {
            // Keep native channel-cache effects and exceptions first. The
            // original factory's Owner==myPlayer branch alone reaches here.
            player.TryUpdateChannel(projectile);Companions.CompanionHooks.ProjectileBorn(player,projectile);ProjectileCreated(player,projectile);
            if(projectile.type>=76 && projectile.type<=78)Instruments.InstrumentHooks.Born(player,projectile,source);
        }
        internal static Exception FoxsparksSetupError {get;private set;}
        private static void InstallFoxsparks()
        {
            FoxsparksSetupError=null;
            try
            {
                var method=typeof(Player).GetMethod("TryUsingFoxsparksAbility",BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(bool)},null);
                var body=method?.GetMethodBody();
                if(method==null || !method.IsPrivate || method.ReturnType!=typeof(bool) || body==null || body.ExceptionHandlingClauses.Count!=0)
                    throw new MissingMethodException("tools-abi: Player.TryUsingFoxsparksAbility(bool)");
                harmony.Patch(method,transpiler:Hook(nameof(FoxsparksHandOutlet)));
            }
            // This optional outlet cannot take down general Tools or ordinary
            // summon placement. An unsupported body simply lends no cursor.
            catch(Exception error){FoxsparksSetupError=error;}
        }
        private static IEnumerable<CodeInstruction> FoxsparksHandOutlet(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            var code=instructions.ToList();
            var locals=__originalMethod.GetMethodBody().LocalVariables;
            var ai=AccessTools.Field(typeof(Projectile),nameof(Projectile.ai));
            var pool=AccessTools.Field(typeof(Main),nameof(Main.projectile));
            var dummyTime=AccessTools.Method(typeof(Player),nameof(Player.SetDummyItemTime),new[]{typeof(int)});
            int mode=-1,success=-1;
            for(int i=0;i<code.Count-1;i++)
            {
                if(code[i].blocks.Count!=0)throw new InvalidOperationException("tools-abi: Foxsparks unexpected exception region");
                if(code[i].LoadsConstant(1) && code[i+1].opcode==OpCodes.Ret)
                {
                    if(success>=0)throw new InvalidOperationException("tools-abi: Foxsparks success must be unique");
                    success=i;
                }
                if(i+4<code.Count && code[i].IsLdloc() && code[i+1].LoadsField(ai) && code[i+2].LoadsConstant(0) &&
                    code[i+3].opcode==OpCodes.Ldc_R4 && Equals(code[i+3].operand,1000f) && code[i+4].opcode==OpCodes.Stelem_R4)
                {
                    if(mode>=0)throw new InvalidOperationException("tools-abi: Foxsparks native hand write must be unique");
                    mode=i;
                }
            }
            int dummy=code.FindIndex(i=>i.Calls(dummyTime));
            if(mode<4 || dummy<=mode || success<=dummy || dummy!=code.FindLastIndex(i=>i.Calls(dummyTime)) ||
                code[dummy-2].opcode!=OpCodes.Ldarg_0 || !code[dummy-1].LoadsConstant(2) ||
                code[success].labels.Count==0 || code[success+1].labels.Count!=0)
                throw new InvalidOperationException("tools-abi: Foxsparks native hand success outlet");
            int successBranches=0;
            for(int i=0;i<code.Count;i++)
            {
                var branch=code[i];
                if(!(branch.operand is Label label) || !code[success].labels.Contains(label))continue;
                if(i<=dummy || i>=success || branch.opcode!=OpCodes.Bgt && branch.opcode!=OpCodes.Bgt_S)
                    throw new InvalidOperationException("tools-abi: Foxsparks success can bypass the native hand");
                successBranches++;
            }
            if(successBranches!=1)throw new InvalidOperationException("tools-abi: Foxsparks native success join");
            int body=code[mode].LocalIndex(),stores=0;
            for(int i=0;i+3<mode;i++)
                if(code[i].LoadsField(pool) && code[i+1].IsLdloc() && code[i+2].opcode==OpCodes.Ldelem_Ref &&
                    code[i+3].IsStloc() && code[i+3].LocalIndex()==body)stores++;
            if(body<0 || body>=locals.Count || locals[body].LocalType!=typeof(Projectile) || stores!=1)
                throw new InvalidOperationException("tools-abi: Foxsparks selected Projectile local");

            var guard=code[mode-1];
            var shotType=AccessTools.Field(typeof(Projectile),nameof(Projectile.type));
            if(!code[mode-4].IsLdloc() || code[mode-4].LocalIndex()!=body || !code[mode-3].LoadsField(shotType) ||
                !code[mode-2].LoadsConstant(ProjectileID.PalworldMinionTrustyFoxsparks) ||
                guard.opcode!=OpCodes.Bne_Un_S && guard.opcode!=OpCodes.Bne_Un || !(guard.operand is Label skip) ||
                code.FindIndex(i=>i.labels.Contains(skip))<=success+1)
                throw new InvalidOperationException("tools-abi: Foxsparks native selection/failure branch");
            // The trusty-type miss skips over the success outlet. Widen the
            // original near-limit short branch before adding bytes in its span.
            guard.opcode=OpCodes.Bne_Un;
            // Both the sound branch and its fallthrough must report the same
            // selected native body before returning true, with a clean stack.
            var player=new CodeInstruction(OpCodes.Ldarg_0);
            player.labels.AddRange(code[success].labels);code[success].labels.Clear();
            code.InsertRange(success,new[]{player,new CodeInstruction(code[mode].opcode,code[mode].operand),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ToolHooks),nameof(NativeFoxsparksStarted)))});
            return code;
        }
        private static void NativeFoxsparksStarted(Player player,Projectile shot)
        {
            var attack=host?.Combat?.Attack;
            try{attack?.Control.FoxsparksStarted(player,shot);}catch(Exception error){attack?.FailLocal(error);}
        }
        private static IEnumerable<CodeInstruction> ConstructionInputTail(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();int start,end;
            Items.ItemMaterialPreparation.LocateNativeInputTail(code,out start,out end);
            var before=new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Items.ItemMaterialPreparation),nameof(Items.ItemMaterialPreparation.BeforeNativeInputTail)));
            var after=new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Items.ItemMaterialPreparation),nameof(Items.ItemMaterialPreparation.AfterNativeInputTail)));
            before.labels.AddRange(code[start].labels);code[start].labels.Clear();
            after.labels.AddRange(code[end].labels);code[end].labels.Clear();
            code.Insert(end,after);code.Insert(start,before);return code;
        }
        private static Exception ConstructionDrawFinal(Exception __exception)
        {if(__exception!=null)Items.ItemMaterialPreparation.AfterNativeInputTail();return __exception;}
        private static bool InventoryToggle(Player __instance){return Items.ItemMaterialPreparation.BeforeNativeInventoryToggle(__instance);}
        private static void InventoryOpen(){Items.ItemMaterialPreparation.BeforeNativeInventoryOpen();}
        private static void InterfaceBefore(out Items.ItemMaterialPreparation.PresentationScope __state)
        { host?.Input.BeginSlots();Items.ItemMaterialPreparation.BeginHiddenPresentation(out __state); }
        private static void RecordSlot(Microsoft.Xna.Framework.Vector2 __4)
        {
            if(host?.Input.RecordingSlots!=true)return;
            var back=Terraria.GameContent.TextureAssets.InventoryBack?.Value;
            if(back!=null)host.Input.RecordSlot(__4,back.Width*Main.inventoryScale,back.Height*Main.inventoryScale);
        }
        private static void InterfaceAfter(Items.ItemMaterialPreparation.PresentationScope __state)
        { Items.ItemMaterialPreparation.EndHiddenPresentation(__state); }
        private static Exception InterfaceFinal(Items.ItemMaterialPreparation.PresentationScope __state,Exception __exception)
        { host?.Input.EndSlots(__exception==null);Items.ItemMaterialPreparation.EndHiddenPresentation(__state);return __exception; }
        private static void MouseDisplay(ref Item __result)
        { __result=Items.ItemMaterialPreparation.PresentMouseItem(__result); }
        private static IEnumerable<CodeInstruction> ConstructionHotbarPresentation(IEnumerable<CodeInstruction> instructions)
        {
            var inventory=AccessTools.Field(typeof(Player),nameof(Player.inventory));
            var selected=AccessTools.PropertyGetter(typeof(Player),nameof(Player.selectedItem));
            var selectedState=typeof(Player).GetNestedType("SelectedItemState",BindingFlags.Public|BindingFlags.NonPublic);
            var activeOverride=AccessTools.PropertyGetter(selectedState,"HasActiveOverride");
            var held=AccessTools.PropertyGetter(typeof(Player),"HeldItem");
            var owner=typeof(Items.ItemMaterialPreparation);
            int arrays=0,selections=0,overrides=0;
            // Only this native draw method reads the mapped references. No
            // ItemSlot.Handle/LeftClick or material consumer receives the view.
            foreach(var instruction in instructions)
            {
                yield return instruction;
                string method=null;
                if(instruction.LoadsField(inventory)){method=nameof(Items.ItemMaterialPreparation.PresentHotbarInventory);arrays++;}
                else if(instruction.Calls(selected)){method=nameof(Items.ItemMaterialPreparation.PresentHotbarSelection);selections++;}
                else if(instruction.Calls(activeOverride)){method=nameof(Items.ItemMaterialPreparation.PresentHotbarOverride);overrides++;}
                else if(instruction.Calls(held))method=nameof(Items.ItemMaterialPreparation.PresentHotbarHeldItem);
                if(method!=null)yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(owner,method));
            }
            if(arrays==0 || selections==0 || overrides==0)throw new InvalidOperationException("Original hotbar presentation reads changed.");
        }
        private static void ShotBefore(Player __instance,Item __1,bool __3,out Combat.HostAttackControl.ShotReceipt __state)
        {
            __state=null;
            // The note is already aimed at a validated pitch. A second
            // borrower here would change the actual magical-harp sound.
            if(Instruments.InstrumentHooks.Playback?.Active?.Owns(__instance,__1)==true)return;
            var attack=host?.Combat?.Attack;if(attack==null)return;Combat.CombatCursorScope cursor=null;
            try{cursor=attack.BeginShot(__instance,__1,__3);__state=attack.Control.BeginShot(__instance,__1,cursor);}
            catch(Exception error){cursor?.End();attack.FailLocal(error);}
        }
        private static void ShotAfter(Combat.HostAttackControl.ShotReceipt __state){__state?.Owner.EndShot(__state);}
        private static Exception ShotFinal(Combat.HostAttackControl.ShotReceipt __state,Exception __exception){__state?.Owner.EndShot(__state);return __exception;}
        private static void PlacementCheckBefore(Player __instance,Item __0,out Combat.CombatCursorScope __state)
        {__state=null;try{__state=host?.Combat?.Attack?.BeginPlacement(__instance,__0,false);}catch(Exception error){host?.Combat?.Attack?.FailLocal(error);}}
        private static void PlacementCheckAfter(Combat.CombatCursorScope __state){__state?.End();}
        private static Exception PlacementCheckFinal(Combat.CombatCursorScope __state,Exception __exception){__state?.End();return __exception;}
        private struct KillLease {internal Combat.HostAttackControl Owner;internal int Key;internal Combat.CombatCursorScope Cursor;}
        private static void KillBefore(Projectile __instance,out KillLease __state)
        {__state=new KillLease{Owner=host?.Combat?.Attack?.Control,Key=(int)__instance.key};try{__state.Cursor=__state.Owner?.BeginKill(__instance);}catch(Exception error){host?.Combat?.Attack?.FailLocal(error);}}
        // Kill may consume the registered source (bubble child direction).
        // Retire only after that native consumer and its cursor return finish;
        // finalizer cleanup is idempotent and never suppresses native errors.
        private static void EndKill(Projectile shot,ref KillLease state)
        {var receipt=state;state=default(KillLease);try{receipt.Cursor?.End();}finally{receipt.Owner?.Retired(shot,receipt.Key);}}
        private static void KillAfter(Projectile __instance,ref KillLease __state){EndKill(__instance,ref __state);}
        private static Exception KillFinal(Projectile __instance,ref KillLease __state,Exception __exception)
        {if(__exception!=null)EndKill(__instance,ref __state);return __exception;}
        private static void DamageBefore(Projectile __instance,out Combat.HostAttackControl.ShotReceipt __state)
        {__state=null;try{__state=host?.Combat?.Attack?.Control.BeginDamage(__instance);}catch(Exception error){host?.Combat?.Attack?.FailLocal(error);}}
        internal static void Uninstall(){foreach(var m in harmony.GetPatchedMethods().ToArray())harmony.Unpatch(m,HarmonyPatchType.All,harmony.Id);host=null;deferredSync=null;}
        private static void Pick(Player __instance,ref int __0,ref bool __result){host?.Use.Pick(__instance,ref __0,ref __result);}
        private static void TargetBefore(Player __0){host?.Use.BeforeTargetResolution(__0);}
        private static void TargetAfter(Player __0,bool __runOriginal)
        {if(__runOriginal)host?.Use.AfterTargetResolution(__0);else host?.Use.TargetResolutionSkipped(__0);}
        private static Exception TargetFinal(Player __0,Exception __exception){if(__exception!=null)host?.Use.TargetResolutionFailed(__0);return __exception;}
        private static void PlayerUpdateAfter(Player __instance){FinishInstrumentSync(__instance);host?.Use.FinishPlayerUpdate(__instance,null);}
        private static Exception PlayerUpdateFinal(Player __instance,Exception __exception){if(__exception!=null)host?.Use.FinishPlayerUpdate(__instance,__exception);return __exception;}
        [HarmonyPriority(Priority.First)]
        private static bool Sync(Player __instance)
        {
            bool defer=false;
            if(ReferenceEquals(__instance,host?.Player))
            {deferredSync=null;host.Mining.ObserveManual();host.Afk?.BeforeSync(__instance);host.Combat?.Use.BeforeSync(__instance);defer=Main.netMode==1 && (host.Combat?.Use.DeferSync??false);}
            host?.Use.BeforeSync(__instance);
            if(ReferenceEquals(__instance,host?.Player))
            {
                instrumentSync=!defer && Main.netMode==1 && Instruments.InstrumentHooks.Playback?.WantsSync(__instance)==true;
                defer|=instrumentSync;
            }
            if(defer){deferredSync=__instance;deferredSyncStep=Main.GameUpdateCount;deferredSyncSession=host.Runtime.Generation;}
            return !defer;
        }
        // The original diff-based packet outlet runs once after right-click
        // interaction/usage arbitration. Reverse patch avoids running another
        // owner's Sync prefix twice or reproducing vanilla's network rules.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void NativeSync(Player player){throw new InvalidOperationException("Original input sync not installed.");}
        private static void Interactions(Player __instance)
        {
            if(!ReferenceEquals(__instance,host?.Player))return;
            host.Combat?.Use.AfterInteractions(__instance);host.Combat?.Handoff.AfterInteractions(__instance);
            if(!instrumentSync && ReferenceEquals(deferredSync,__instance))
            {deferredSync=null;if(deferredSyncStep==Main.GameUpdateCount && deferredSyncSession==host.Combat.Runtime.Generation && host.Combat.Runtime.IsSessionActive)NativeSync(__instance);}
        }
        // Flush once even if a menu or a competing owner vetoes this note
        // after Sync. A player update which skipped ItemCheck also owes the
        // original control diff. Never replay it in another world step.
        private static void FinishInstrumentSync(Player player)
        {
            if(!instrumentSync || !ReferenceEquals(deferredSync,player))return;
            deferredSync=null;instrumentSync=false;
            if(deferredSyncStep==Main.GameUpdateCount && deferredSyncSession==host.Runtime.Generation &&
                ReferenceEquals(player,host.Player))NativeSync(player);
        }
        internal static void ReleaseInstrumentInput(Player player, long session)
        {
            // Packet 13 records the pressed input in OnControlsSynced, but
            // Main.TrySyncingMyPlayer will clone the restored hand later in
            // this same step. Ask vanilla to diff the returned input now,
            // before that clone can hide the release from the next update.
            if (Main.netMode == 1 && !player.controlUseItem && Main.clientPlayer.controlUseItem &&
                ReferenceEquals(host?.Player, player) && host.Runtime.Generation == session)
                NativeSync(player);
        }
        private static Exception InteractionsFinal(Player __instance,Exception __exception)
        {if(__exception!=null && ReferenceEquals(__instance,host?.Player)){deferredSync=null;host.Combat?.Handoff.Interrupted();host.Combat?.Use.Stop();}return __exception;}
        private static void Started(Player __instance,Item __0)
        {
            var use=Instruments.InstrumentHooks.Playback?.Active;
            if(use!=null && use.Owns(__instance,__0)){use.OnStarted();return;}
            host?.Use.Started(__instance);host?.Fishing.ObserveCast(__instance,__0);host?.FishingStarted?.Invoke(__instance,__0);host?.Combat?.Use.Started(__instance,__0);host?.Combat?.WhipSwitch.Started(__instance,__0);
            host?.Afk?.Started(__instance,__0);
            try{host?.Combat?.Attack?.StartedHand(__instance,__0);}catch(Exception error){host?.Combat?.Attack?.FailLocal(error);}
        }
        private static void AfterReuse(Player __instance){host?.Combat?.Use.AfterReuse(__instance);host?.Afk?.AfterReuse(__instance);}
        private static void ProjectileCreated(Player __instance,Projectile __0){
#if JMR_AIM_LIGHT
            Combat.Prediction.AimLightTrace.PrismBirth(__instance,__0);
#endif
            // Preserve construction's former priority-first birth observer.
            host?.BuildProjectile?.Invoke(__instance,__0);host?.Use.ObserveProjectile(__instance,__0);host?.FishingProjectile?.Invoke(__instance,__0);host?.Combat?.Use.Created(__instance,__0);host?.Combat?.WhipSwitch.Created(__instance,__0);host?.Afk?.Created(__instance,__0);host?.Combat?.Attack?.Control.Created(__instance,__0);}
        // Vanilla has finished ALL NPC slots here, but has not advanced any
        // projectile. Finite held volleys must capture their full receiver and
        // chase scene at this boundary, once; individual AI only consumes it.
        private static void BeforeProjectileWorld(out Combat.HostCombatExperiments.WorldScope __state)
        {
            __state=default(Combat.HostCombatExperiments.WorldScope);
            host?.Combat?.Attack?.PrepareControlledProjectileWorld();
            // Forecast preparation remains outside live mutation scope. Only
            // this real native world phase grants experimental consumers access.
            __state=host?.Combat?.Experiments?.BeginWorld()??default(Combat.HostCombatExperiments.WorldScope);
        }
        private static void AfterProjectileWorld(Combat.HostCombatExperiments.WorldScope __state){Combat.HostCombatExperiments.EndWorld(__state);}
        private static Exception FinalProjectileWorld(Exception __exception,Combat.HostCombatExperiments.WorldScope __state)
        {Combat.HostCombatExperiments.EndWorld(__state);return __exception;}
        // This call's receipt chooses its owner, even if that action has since
        // stopped or another one began. A value receipt adds no idle allocation;
        // the out scope is published before Combat borrows any input.
        private struct ProjectileLease {internal long Token;internal ToolUse Tool;internal Combat.CombatUse Combat;internal Combat.CombatInputScope Scope;internal Combat.CombatCursorScope Attack;internal Combat.HostAttackControl.ShotReceipt Derived;internal AfkMode.HostAfkMode Afk;internal AfkMode.HostAfkMode.Scope AfkScope;
            internal bool FirstNoteAI;
#if JMR_AIM_LIGHT
            internal bool Prism;
#endif
        }
        private static void ProjectileBefore(Projectile __instance,out ProjectileLease __state)
        {
            __state=default(ProjectileLease);var current=host;
#if JMR_AIM_LIGHT
            __state.Prism=Combat.Prediction.AimLightTrace.PrismToolBefore(current?.Combat,__instance);
#endif
            if(current==null)return;
            __state.FirstNoteAI=__instance.aiStyle==21 && __instance.soundDelay==0 && __instance.type>=76 && __instance.type<=78;
            __state.Afk=current.Afk;__state.AfkScope=__state.Afk?.BeginProjectile(__instance);
            __state.Combat=current.Combat?.Use;
            __state.Combat?.BeginProjectile(__instance,out __state.Scope);
#if JMR_AIM_LIGHT
            if(__state.Prism)Combat.Prediction.AimLightTrace.PrismBeginPoint();
#endif
            try{__state.Attack=current.Combat?.Attack?.Control.BeginAI(__instance);
#if JMR_AIM_LIGHT
                if(__state.Prism)Combat.Prediction.AimLightTrace.PrismEndPoint();
#endif
                __state.Derived=current.Combat?.Attack?.Control.BeginDerived(__instance);}catch(Exception error){current.Combat?.Attack?.FailLocal(error);}
#if JMR_AIM_LIGHT
            if(__state.Prism){Combat.Prediction.AimLightTrace.PrismEndPoint();Combat.Prediction.AimLightTrace.PrismBorrowed(__state.Attack);}
#endif
            if(__state.Scope!=null || !current.Use.OwnsProjectile(__instance))return;
            __state.Tool=current.Use;__state.Token=current.Use.Operation;current.Use.BeginProjectile();
        }
        private static void EndProjectile(Projectile shot,ref ProjectileLease state,Exception error)
        {
            // Consume before dispatch: Postfix plus a later failing postfix's
            // Finalizer must not notify/return twice or touch a successor.
            var receipt=state;state=default(ProjectileLease);
            if(receipt.FirstNoteAI)Instruments.InstrumentHooks.AfterAI(shot,error);
            receipt.Attack?.End();
            receipt.Derived?.Owner.EndShot(receipt.Derived);
            try{receipt.Afk?.AfterProjectile(shot);}finally{receipt.AfkScope?.End(error);}
            if(receipt.Scope!=null)receipt.Combat.EndProjectile(shot,receipt.Scope,error);
            else if(receipt.Token>0)receipt.Tool.EndProjectile(receipt.Token,error);
#if JMR_AIM_LIGHT
            if(receipt.Prism)Combat.Prediction.AimLightTrace.PrismToolAfter(error);
#endif
        }
        private static void ProjectileAfter(Projectile __instance,ref ProjectileLease __state){EndProjectile(__instance,ref __state,null);}
        private static Exception ProjectileFinal(Projectile __instance,ref ProjectileLease __state,Exception __exception){if(__exception!=null)EndProjectile(__instance,ref __state,__exception);return __exception;}
        private static void CursorSyncBefore(Player __instance,out Items.ItemMaterialPreparation.CursorSyncScope __state)
        {__state=Items.ItemMaterialPreparation.BeforeNativeCursorSync(__instance);}
        private static Exception CursorSyncFinal(Items.ItemMaterialPreparation.CursorSyncScope __state,Exception __exception)
        {Items.ItemMaterialPreparation.AfterNativeCursorSync(__state,__exception);return __exception;}
        private static void DeathBefore(Player __instance,out Items.ItemMaterialPreparation.DeathScope __state)
        {__state=Items.ItemMaterialPreparation.EnterDeathCall(__instance);}
        private static void Boundary(Player __instance,out Items.ItemMaterialPreparation.DeathScope __state)
        {
            __state=Items.ItemMaterialPreparation.EnterDeathCall(__instance);
            Items.ItemMaterialPreparation.BeforeDeathInventory(__instance);
            if(ReferenceEquals(__instance,host?.Items.World.SessionPlayer))host.Use.DeathInventoryBoundary(__instance);
        }
        private static Exception DeathFinal(Items.ItemMaterialPreparation.DeathScope __state,Exception __exception)
        {Items.ItemMaterialPreparation.LeaveDeathCall(__state);return __exception;}
        // Reference state exists before Begin; even a Prefix exception midway
        // through temporary input borrowing reaches the same idempotent cleanup.
        private sealed class Lease {internal long Token,Generation;internal Combat.CombatInputScope Combat;internal Combat.HostAttackAim.PlacementUse Placement;internal Blueprint.BlueprintHooks.MouseLease Blueprint;internal AfkMode.HostAfkMode.Scope Afk;internal Instruments.InstrumentUse Instrument;}
        private static void SeedBoundary(Player player){if(ReferenceEquals(player,host?.Player))host.Herbs.InvalidateSeeds();}
        // Select from the captured physical sample before optional Facing and
        // before vanilla builds this action's pose; input leases follow it.
        private static void Before(Player __instance,out Lease __state)
        {
            __state=null;SeedBoundary(__instance);if(host==null)return;
            // Capture is a local world editor, not a UI owner. Deny new tool /
            // combat leases before they can inject fresh held-item input, and
            // mask raw mouse only inside this exact native world consumer.
            if(Blueprint.BlueprintHooks.Blocks(__instance) && !(host.Use.Building && host.Use.ActionValid))
            {__state=new Lease{Blueprint=Blueprint.BlueprintHooks.BeginHeld(__instance)};return;}
            if(ReferenceEquals(__instance,host.Player))
            {
                var player=Instruments.InstrumentHooks.Playback;
                if(player!=null)
                {
                    try
                    {
                        var note=player.Begin(__instance,instrumentSync && ReferenceEquals(deferredSync,__instance) &&
                            deferredSyncStep==Main.GameUpdateCount && deferredSyncSession==host.Runtime.Generation);
                        if(note!=null)__state=new Lease{Instrument=note};
                    }
                    catch(Exception){player.Suspend("演奏操作未能完成");}
                    FinishInstrumentSync(__instance);
                    if(__state?.Instrument!=null)return;
                }
                if(host.Afk?.Running==true){__state=new Lease();__state.Afk=host.Afk.Begin(__instance);}
                host.Combat?.Attack?.PrepareNatural();host.Combat?.Facing.Apply(__instance);
                if(Combat.HostPlacementAttack.Handles(__instance.HeldItem))
                {var placement=host.Combat?.Attack?.EnterPlacementUse(__instance);if(placement!=null){if(__state==null)__state=new Lease();__state.Placement=placement;}}
            }
            if(host.Combat?.Use.Active??false){if(__state==null)__state=new Lease();__state.Combat=host.Combat.Use.Begin(__instance);return;}
            if(!host.Use.Active)return;if(__state==null)__state=new Lease();__state.Token=host.Use.Operation;__state.Generation=host.Use.NativeGeneration+1;host.Use.Begin(__instance);
        }
        private static void After(Player __instance,Lease __state)
        {
            if(__state?.Instrument!=null){__state.Instrument.End(true);return;}
            try{SeedBoundary(__instance);host?.Use.End(__instance,__state?.Token??0,null,__state?.Generation??0);host?.Combat?.Use.End(__state?.Combat,null);if(ReferenceEquals(__instance,host?.Player))host.Combat?.Facing.Apply(__instance);}finally{try{__state?.Placement?.End();__state?.Blueprint?.End();}finally{__state?.Afk?.End(null);}}
        }
        private static Exception Final(Player __instance,Lease __state,Exception __exception)
        {
            if(__state?.Instrument!=null){__state.Instrument.End(false);return __exception;}
            try{if(__exception!=null){SeedBoundary(__instance);host?.Use.End(__instance,__state?.Token??0,__exception,__state?.Generation??0);host?.Combat?.Use.End(__state?.Combat,__exception);}}finally{try{__state?.Placement?.End();__state?.Blueprint?.End();}finally{__state?.Afk?.End(__exception);}}return __exception;
        }
        // Closing/failure can leave an exact Using/Returning receipt alive.
        // Observe selection for that finite duty without enabling world tools;
        // native cursor override 58 otherwise consumes the buffered change
        // before the next inventory tail can see the player's new selection.
        private static bool PreparationSelection {get{return Items.ItemMaterialPreparation.Current?.HasWork==true;}}
        private static bool SelectionPlayer(Player p)
        { return host != null && (ReferenceEquals(p, host.Player) || Items.ItemMaterialPreparation.Current?.ObservesRetainedSelection(host, p) == true); }
        private static void Select(Player ___player,int __0)
        {
            if(host==null)return;
            bool tools=host.Enabled || host.Combat?.Enabled==true || host.Afk?.Running==true || PreparationSelection;
            if(!tools && !host.Input.UseGesture.Enabled || !SelectionPlayer(___player) || host.Use.Returning ||
                host.Items.ReturningSelection || host.Combat?.Use.Selecting==true || host.Combat?.WhipSwitch.Selecting==true)return;
            manualBuffered=true;
            host.Input.ManualSelectionFrame=host.Input.Frame;
            if(tools){host.Afk?.ManualSelection(__0);host.ManualSelection();}
        }
        private static void SelectionUpdate(Player ___player)
        {
            host?.Afk?.BeforeSelection(___player);
            host?.Combat?.Handoff.BeforeSelection(___player);
            host?.Combat?.WhipSwitch.BeforeSelection(___player);
            if(!SelectionPlayer(___player))return;
            // Use.Active can keep Enabled true during failed Using cleanup.
            // A retained player only needs buffer handoff bookkeeping; never
            // resume NPC action epochs or ordinary selectors for that branch.
            bool enabled=ReferenceEquals(___player,host.Player) && host.Enabled;
            if(!enabled && !PreparationSelection && !host.Input.UseGesture.Enabled)return;
            if(enabled)host.Npcs.BeginActions(host.Input.Frame);
            // Only a genuine Select owns a buffered manual handoff. Another
            // automatic owner returning its lease is not a new player intent.
            if(!___player.selectedItemState.HasBufferedChange)manualBuffered=false;
            else if(manualBuffered)
            {
                host.Input.ManualSelectionFrame=host.Input.Frame;
                if(enabled || PreparationSelection)host.ManualSelectionFrame=host.Input.Frame;
            }
        }
        private static void SelectionAfter(Player ___player){host?.Combat?.Handoff.AfterSelection(___player);host?.Combat?.WhipSwitch.SelectionApplied(___player);}
        // Pets and other projectile consumers also call Player.PickTile. Only
        // the exact native held-tool scope may establish a manual first hit.
        private static bool MiningEnter(Player __instance,Item __0,int __2,int __3,out NativeMiningScope __state)
        {
            __state=miningScope;
            if (!HostCompanions.AllowConstructionHit(__instance,__2,__3,"mine")) return false;
            if (host==null || !ReferenceEquals(__instance,host.Player)) return true;
            // A construction pick must never start a new automatic ore vein.
            if (host.Use.Demolishing) return host.Use.AllowBuildConsumerAt(ToolBuildConsumer.Mining,__2,__3);
            if(host.Mode(2)!=0)miningScope=new NativeMiningScope{Player=__instance,Item=__0,X=__2,Y=__3};
            return true;
        }
        private static bool AllowReplant(Player __instance) =>
            !(host!=null && ReferenceEquals(__instance,host.Player) && host.Use.Demolishing) && !HostCompanions.IsConstructionHand(__instance);
        private static bool BeforeConstructionSweep(Player __instance,Item __0,ref Microsoft.Xna.Framework.Rectangle __1,bool[] __2,bool __3)
        {
            if(__0.type==1305 && Instruments.InstrumentHooks.Playback?.Axe(__instance,__0)?.AllowCut(__instance,__1,__2,__3)==false)return false;
            // Only the aimed plant inside the original melee rectangle may
            // be cut. A later animation tail cannot sweep the next region.
            if (AllowReplant(__instance)) return true;
            int x=Player.tileTargetX,y=Player.tileTargetY;
            if (!__1.Intersects(new Microsoft.Xna.Framework.Rectangle(x*16,y*16,16,16)) ||
                !HostCompanions.AllowConstructionHit(__instance,x,y,"cut")) return false;
            if (host!=null && ReferenceEquals(__instance,host.Player) && !host.Use.AllowBuildConsumerAt(ToolBuildConsumer.Cut,x,y)) return false;
            __1=new Microsoft.Xna.Framework.Rectangle(x*16+1,y*16+1,1,1);
            return true;
        }
        private static void MiningLeave(NativeMiningScope __state){miningScope=__state;}
        private static Exception MiningFinal(NativeMiningScope __state,Exception __exception){miningScope=__state;return __exception;}
        private static void BeforePick(Player __instance,int __0,int __1,out AutoMining.ManualHit __state){__state=ReferenceEquals(__instance,miningScope.Player) && ReferenceEquals(__instance.HeldItem,miningScope.Item) && __0==miningScope.X && __1==miningScope.Y?host.Mining.BeforePick(__instance,__0,__1):default(AutoMining.ManualHit);}
        private static void AfterPick(Player __instance,int __0,int __1,AutoMining.ManualHit __state)
        {
            HostCompanions.ObserveConstructionPick(__instance,__0,__1);
            host?.Mining.AfterPick(__instance,__state);
        }
        private struct PlantScope {internal HerbHarvest.HarvestReceipt Harvest;internal Action<Exception> Build;}
        [HarmonyPriority(Priority.First)]
        private static bool BeforePlant(Player __instance,out PlantScope __state)
        {
            __state=new PlantScope{Harvest=host?.Herbs.BeforePlant(__instance)??default(HerbHarvest.HarvestReceipt)};
            if(host==null || !ReferenceEquals(__instance,host.Player))return true;
            if(host.Use.Building){__state.Build=host.Use.BeginBuildConsumerScope(ToolBuildConsumer.Tiles);return host.Use.AllowBuildPlacement(false);}
            return !host.Use.InNativeUse || !host.Use.Is(ToolKind.Harvest) && !host.Use.Is(ToolKind.Seed) || host.Use.ActionValid;
        }
        private static bool BeforeWall(Player __instance)
        {return host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Building || host.Use.AllowBuildPlacement(true);}
        // Replacement precedes PlaceIt in vanilla. An ordinary placement lease
        // never authorizes occupied terrain; Hoik supplies its exact next step.
        private static bool BeforeTileReplacement(Player __instance, bool __0, ref bool __result)
        {
            if(host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Building)return true;
            if(host.Use.AllowBuildConsumer(ToolBuildConsumer.TileReplacement))return true;
            __result=__0;return false;
        }
        private static bool BeforeTileChoice(Player __instance,bool __0,TileObject __1,int __2)
        {return host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Building || host.Use.AllowBuildTileChoice(__0,__1,__2);}
        private static void BeforeBuildPreparation(Player __instance,out Action<bool> __state)
        {__state=ReferenceEquals(__instance,host?.Player)?host.Use.BeginBuildPreparation():null;}
        private static void AfterBuildPreparation(bool __result,Action<bool> __state){__state?.Invoke(__result);}
        private static Exception FinalBuildPreparation(Action<bool> __state,Exception __exception)
        {if(__exception!=null)__state?.Invoke(false);return __exception;}
        private static void AfterPlant(Player __instance,PlantScope __state){try{host?.Herbs.AfterPlant(__instance,__state.Harvest);}finally{__state.Build?.Invoke(null);}}
        private static Exception FinalPlant(PlantScope __state,Exception __exception){if(__exception!=null)__state.Build?.Invoke(__exception);return __exception;}
        private static bool BuildConsumer(Player p,ToolBuildConsumer kind,int x,int y,Item material=null,bool wall=false,bool animation=true)
        {return host==null || !ReferenceEquals(p,host.Player) || !host.Use.Building || host.Use.AllowBuildConsumerAt(kind,x,y,material,wall,animation);}
        private static bool BeforePound(Player __instance,int __3,int __4){return HostCompanions.AllowConstructionHit(__instance,__3,__4,"hammer") && BuildConsumer(__instance,ToolBuildConsumer.Hammer,__3,__4);}
        private static bool BeforeHitWall(Player __instance,int __1,int __2){return HostCompanions.AllowConstructionHit(__instance,__1,__2,"remove_wall") && BuildConsumer(__instance,ToolBuildConsumer.HittingWall,__1,__2);}
        private static bool BeforeBrush(Player __instance){return BuildConsumer(__instance,ToolBuildConsumer.Paintbrush,Player.tileTargetX,Player.tileTargetY);}
        private static bool BeforeRoller(Player __instance){return BuildConsumer(__instance,ToolBuildConsumer.PaintRoller,Player.tileTargetX,Player.tileTargetY);}
        private static bool BeforeChristmasTreeOrnament(Player __instance)
        { return BuildConsumer(__instance, ToolBuildConsumer.ChristmasTreeOrnament, Player.tileTargetX, Player.tileTargetY); }
        private static bool BeforeScrape(Player __instance,int __0,int __1){return BuildConsumer(__instance,ToolBuildConsumer.PaintScraper,__0,__1);}
        private static bool BeforeScrapeMoss(Player __instance,int __0,int __1){return BuildConsumer(__instance,ToolBuildConsumer.LongMoss,__0,__1);}
        private static bool BeforePainting(Player __instance,int __0,int __1,bool __2,bool __3)
        {return BuildConsumer(__instance,__2?ToolBuildConsumer.PaintRoller:ToolBuildConsumer.Paintbrush,__0,__1,null,__2,__3);}
        private static bool BeforeApplyPaint(Player __instance,int __0,int __1,bool __2,bool __3,Item __4)
        {return BuildConsumer(__instance,ToolBuildConsumer.ApplyPaint,__0,__1,__4,__2,__3);}
        private static bool BeforeApplyCoating(Player __instance,int __0,int __1,bool __2,bool __3,Item __4)
        {return BuildConsumer(__instance,ToolBuildConsumer.ApplyCoating,__0,__1,__4,__2,__3);}
        [HarmonyPriority(Priority.First)]
        private static bool BeforeWiring(Player __instance,out Action<Exception> __state)
        {
            __state=null;if(host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Building)return true;
            __state=host.Use.BeginBuildConsumerScope(ToolBuildConsumer.Wiring);
            return host.Use.AllowBuildConsumer(ToolBuildConsumer.Wiring);
        }
        private static void AfterWiring(Action<Exception> __state){__state?.Invoke(null);}
        private static Exception FinalWiring(Action<Exception> __state,Exception __exception){if(__exception!=null)__state?.Invoke(__exception);return __exception;}
        private static bool Catch(Player __instance){return host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Is(ToolKind.Capture) || host.Use.ActionValid;}
        private static bool Mine(Player __instance,Item __0)
        {
            if(__0.type==1305 && __instance.controlUseItem && Instruments.InstrumentHooks.Playback?.Axe(__instance,__0)?.AllowMining(__instance)==false)return false;
            return host==null || !ReferenceEquals(__instance,host.Player) || !host.Use.Is(ToolKind.Mining) || host.Use.ActionValid;
        }
    }
}
