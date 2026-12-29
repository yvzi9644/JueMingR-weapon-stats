using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Items;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatWhipSwitchChecks
    {
        private const BindingFlags Methods=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        private const int MainSlot=8, SideSlot=1, LaterSlot=2, TargetSlot=2;
        private const int WhipMask=1<<CombatOptions.WhipAutoSwitchFeature;
        private const string ActionId="combat.whip-auto-switch";
        private static readonly Vector2 AimPoint=new Vector2(800,666);
        private static readonly List<int> StartedItems=new List<int>();
        private static readonly List<int> ExtraWhipItems=new List<int>();
        private static bool failNextTagQuery;
        private static Action<Item> onUse;

        internal static void Run(object context)
        {
            var combat=Get(context,"Combat");
            var settings=(CombatSettings)Get(combat,"Settings");
            NativeQuickItemChecks.Until(()=>{
                Call(context,"UpdateRuntime");
                return settings.Loaded && ((JueMingR.Features.Tools.ToolSettings[])Get(Get(context,"Tools"),"Settings")).All(x=>x.Loaded);
            });
            CheckF5(context,combat,settings);

            var whip=Get(combat,"WhipSwitch");
            var audit=new Harmony("JueMingR.Tests.WhipSwitch");
            // Only unrelated achievement outlets are skipped. Selection, use,
            // projectiles, NPC damage and public tag state all remain original.
            foreach(string method in new[]{"HandleSpecialEvent","HandleMining","HandleRunning"})
                audit.Patch(typeof(Terraria.GameContent.Achievements.AchievementsHelper).GetMethod(method,Methods),
                    prefix:new HarmonyMethod(typeof(NativeCombatWhipSwitchChecks),nameof(SkipAchievement)));
            audit.Patch(typeof(Player).GetMethod("ItemCheck_StartActualUse",Methods),
                postfix:new HarmonyMethod(typeof(NativeCombatWhipSwitchChecks),nameof(Started)));
            audit.Patch(typeof(Player).GetMethod("ItemCheck_Shoot",Methods),
                postfix:new HarmonyMethod(typeof(NativeCombatWhipSwitchChecks),nameof(Shot)));
            audit.Patch(typeof(TagEffectStack).GetMethod(nameof(TagEffectStack.IsNPCTagged)),
                prefix:new HarmonyMethod(typeof(NativeCombatWhipSwitchChecks),nameof(TagQuery)));
            try
            {
                Closed(context,combat,whip);
                var single=Stable(context,combat,whip,false);
                var crowded=Stable(context,combat,whip,true);
                Require(single.Decisions==crowded.Decisions && single.HotbarReads==crowded.HotbarReads &&
                    single.TagQueries==crowded.TagQueries && single.HitReceipts==crowded.HitReceipts,
                    "adding off-arc NPCs leaves actual switch/receipt work unchanged | one "+single+" | many "+crowded);
                MultiHitKeepsCurrentTarget(context,combat,whip);
                SegmentClocks(context,combat,whip);
                WrongTargetDoesNotCreditSpare(context,combat);
                RejectedHitAndReuse(context,combat,whip);
                SnakeBand(context,combat,whip);
                AirAfterRelease(context,combat,whip);
                CancelBeforeSelection(context,combat,whip);
                RespectBlueprintInput(context,combat,whip);
                OwnershipAndRecovery(context,combat,whip);
                Console.WriteLine("PASS automatic whip switch native workload: off, steady and 80 off-arc NPCs, use/return, manual intent and fault recovery; one "+single+" | many "+crowded);
            }
            finally
            {
                failNextTagQuery=false;
                onUse=null;
                NativeCombatCadenceChecks.Save(combat,new CombatOptions());
                foreach(var method in audit.GetPatchedMethods().ToArray())audit.Unpatch(method,HarmonyPatchType.All,audit.Id);
            }
        }

        private static void CheckF5(object context,object combat,CombatSettings settings)
        {
            var gesture=new NativeHiddenEntryChecks.Gesture(context);
            var p=Main.LocalPlayer;
            var hotkeys=Get(gesture.Shell,"hotkeys");
            var bindings=(HotkeyBindings)Get(hotkeys,"Bindings");
            var registry=(HotkeyRegistry)Get(hotkeys,"Registry");
            var action=registry.Find(ActionId);
            var controls=Get(Get(gesture.Shell,"renderer"),"CombatControls");
            var feedback=Get(context,"ShortFeedback");
            int slots=p.maxTagEffects, mode=Main.GameMode; bool extraAccessory=p.extraAccessory;
            try
            {
                Require(action!=null && action.Context==HotkeyContext.Gameplay && bindings.Get(ActionId)==null &&
                    !settings.Value.Enabled(CombatOptions.WhipAutoSwitchFeature),"whip switch has one unbound gameplay action and defaults off");
                foreach(float scale in new[]{.5f,1f})
                {
                    gesture.Geometry(960,640,scale);
                    gesture.Open(8);
                    var field=gesture.Find("CombatWhipTagSlots");
                    var on=gesture.Find("CombatWhipAutoSwitchOn");
                    var off=gesture.Find("CombatWhipAutoSwitchOff");
                    var interval=gesture.Find("CombatInterval");
                    var key=gesture.Elements.Single(e=>(string)GetOptional(e,"HotkeyTarget")==ActionId);
                    var name=gesture.Elements.Single(e=>(string)GetOptional(e,"Text")=="自动切鞭");
                    Require((string)Get(Get(name,"Description"),"Text")=="按实际buff栏位自动切快捷栏的鞭子",
                        "the actual name element keeps the exact approved hover copy");
                    Require(Get(field,"Kind").ToString()=="Field" && Get(interval,"Kind").ToString()=="Field" &&
                        X(field,"Right")<=X(on,"X") && X(on,"Right")<=X(off,"X") && X(off,"Right")<=X(key,"X") &&
                        X(key,"Right")<=(float)Get(Get(gesture.Layout,"Viewport"),"Width"),
                        "the real readonly field and legacy interval have distinct commands and the whip row fits");
                    float toggleLeft=X(on,"X");
                    float fieldWidth=X(field,"Width");
                    for(int count=1;count<=4;count++)
                    {
                        p.maxTagEffects=count;
                        gesture.Frame(20,20);
                        Require((int)Get(controls,"WhipSlotsTextIndex")==count &&
                            X(gesture.Find("CombatWhipAutoSwitchOn"),"X")==toggleLeft &&
                            X(gesture.Find("CombatWhipTagSlots"),"Width")==fieldWidth,
                            "reading a different original capacity changes only the value, not the toggle geometry");
                    }
                }
                p.armor[3].SetDefaults(ItemID.SilverBracer);
                p.armor[4].SetDefaults(ItemID.SilverShield);
                p.armor[5].SetDefaults(ItemID.MobiusStrip);
                p.armor[6].SetDefaults(ItemID.WickedArmlet);
                p.ResetEffects();
                p.UpdateEquips(p.whoAmI);
                var tagField=Get(gesture.Find("CombatWhipTagSlots"),"Command");
                string hint=(string)Call(controls,"Hint",tagField);
                Require(p.maxTagEffects==4 && hint.Split('\n').Length==4 && hint.Contains(p.armor[3].Name) &&
                    hint.Contains(p.armor[5].Name) && hint.Contains(p.armor[6].Name),
                    "duplicate Silver sources leave one line per original flag with localized item names");
                p.armor[3].TurnToAir();
                p.armor[4].TurnToAir();
                p.armor[6].TurnToAir();
                p.armor[8].SetDefaults(ItemID.SilverShield);
                p.armor[9].SetDefaults(ItemID.WickedArmlet);
                p.extraAccessory=true;
                for(int difficulty=0;difficulty<=2;difficulty++)
                {
                    Main.GameMode=difficulty;
                    p.ResetEffects();
                    p.UpdateEquips(p.whoAmI);
                    hint=(string)Call(controls,"Hint",tagField);
                    Require(p.maxTagEffects==difficulty+2 && hint.Contains(p.armor[8].Name)==(difficulty>=1) &&
                        hint.Contains(p.armor[9].Name)==(difficulty==2),
                        "source list follows native Expert and Master equipment availability");
                }

                long command=settings.AcceptedCommandId;
                gesture.Click(gesture.Find("CombatWhipAutoSwitchOn"));
                NativeQuickItemChecks.Until(()=>{Call(combat,"Poll");return settings.Ready;});
                Require(settings.Value.EnabledMask==WhipMask && settings.AcceptedCommandId>command,
                    "scrolled F5 action changes only the new bit");
                Require(Notices().Length==0,"the F5 button does not publish shortcut feedback");
                InvokeShortcut(false,"自动切鞭 已关闭");
                InvokeShortcut(true,"自动切鞭 已开启");
                gesture.Click(gesture.Find("CombatWhipAutoSwitchOff"));
                NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return settings.Ready;});
                Require(settings.Value.EnabledMask==0 && Notices().Length==0,"the F5 OFF commit retires the earlier shortcut receipt without publishing a new one");
            }
            finally
            {
                foreach(int slot in new[]{3,4,5,6,8,9})p.armor[slot].TurnToAir();
                Main.GameMode=mode;
                p.extraAccessory=extraAccessory;
                p.ResetEffects();
                p.maxTagEffects=slots;
                Call(gesture.Shell,"CloseAndSubmitPosition");
                gesture.Restore();
            }
            Console.WriteLine("PASS automatic whip switch F5 CPU: real layout at two scales, fixed field, original equip sources, default unbound, F5 commit and bidirectional committed shortcut feedback.");

            object[] Notices()=>NativeShortFeedbackChecks.Entries(feedback)
                .Where(entry=>(string)Get(entry,"Id")==ActionId).ToArray();

            void InvokeShortcut(bool enabled,string text)
            {
                long prior=settings.AcceptedCommandId;
                Require(action.Invoke(HotkeyContext.SinglePlayer),"the registered shortcut uses the same persisted switch");
                Require(settings.Busy && settings.AcceptedCommandId>prior &&
                    settings.Value.Enabled(CombatOptions.WhipAutoSwitchFeature)!=enabled && Notices().Length==0,
                    "an accepted shortcut retires its previous notice and waits for the actual save");
                NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return settings.Ready;});
                var notices=Notices();
                Require(settings.CompletionSucceeded && settings.CompletedCommandId==settings.AcceptedCommandId &&
                    settings.Value.EnabledMask==(enabled?WhipMask:0) && notices.Length==1 &&
                    (string)Get(notices[0],"Text")==text,
                    "the real committed shortcut produces exactly one matching local result: "+text);
            }
        }

        private static float X(object element,string property)=>(float)Get(Get(element,"Rect"),property);

        private static void Closed(object context,object combat,object whip)
        {
            Begin(context,combat,false,false);
            var target=Spawn(TargetSlot,Main.LocalPlayer.Center.X+58,NPCID.BlueSlime);
            var before=Read(whip);
            for(int i=0;i<115;i++)Frame(context,true);
            var spent=Read(whip)-before;
            Require(target.life<target.lifeMax && StartedItems.Count>=2 && StartedItems.All(x=>x==ItemID.BlandWhip) &&
                Main.LocalPlayer.selectedItem==MainSlot && spent.IsZero,
                "native held swings still hit with switch off; no feature decisions, scans, tag reads or receipts: "+spent);
            Frame(context,false);
        }

        private static Work Stable(object context,object combat,object whip,bool crowded)
        {
            Begin(context,combat,true,false);
            // One duplicate before the first real spare and one extra after it.
            // The original two-slot capacity therefore admits only ThornWhip.
            var target=Spawn(TargetSlot,Main.LocalPlayer.Center.X+58,NPCID.BlueSlime);
            if(crowded)
                for(int slot=10;slot<90;slot++)Spawn(slot,1400+(slot%10)*12,NPCID.BlueSlime);
            var before=Read(whip);
            for(int i=0;i<105;i++)Frame(context,true);
            var spent=Read(whip)-before;
            Require(target.life<target.lifeMax && Main.LocalPlayer.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,TargetSlot),
                "real projectile damage produces a spare tag on the focused target");
            int spare=StartedItems.IndexOf(ItemID.ThornWhip);
            Require(spare>0 && spare+1<StartedItems.Count && StartedItems[spare+1]==ItemID.BlandWhip &&
                !StartedItems.Contains(ItemID.BoneWhip),
                "one natural spare swing returns to the main while holding throughout; actual uses "+string.Join(",",StartedItems));
            Require(spent.Decisions>=1 && spent.Decisions<=StartedItems.Count &&
                spent.HotbarReads>0 && spent.HotbarReads<=9*(spent.Decisions+1) && spent.TagQueries>0 &&
                spent.TagQueries<=4*spent.Decisions && spent.HitReceipts>=2,
                "steady work is bound to completed swings, one hotbar and four tag candidates: "+spent);
            if(!crowded)
            {
                var p=Main.LocalPlayer;
                var buff=(WhipTagEffect)ItemID.Sets.UniqueTagEffects[ItemID.ThornWhip];
                int index=p.FindBuffIndex(buff.PlayerBuffId);
                Require(index>=0 && p.buffTime[index]>60 && p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,TargetSlot),
                    "both timers are healthy before shortening only the player's buff");
                int spareStarts=StartedItems.Count(x=>x==ItemID.ThornWhip);
                p.buffTime[index]=1;
                UntilFrame(context,68,()=>StartedItems.Count(x=>x==ItemID.ThornWhip)>spareStarts,
                    "the shorter player buff triggers a spare while the public target mark still exists");
                Require(p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,TargetSlot),
                    "the second decision happened before the original NPC mark expired");
            }
            Frame(context,false);
            return spent;
        }

        private static void MultiHitKeepsCurrentTarget(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            const int secondSlot=TargetSlot+1;
            var a=Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            var b=Spawn(secondSlot,p.Center.X+58,NPCID.BlueSlime);
            UntilFrame(context,34,()=>a.life<a.lifeMax && b.life<b.lifeMax,"one original main swing hits two overlapping NPCs");
            Require(StartedItems.SequenceEqual(new[]{(int)ItemID.BlandWhip}) && ((NpcIdentity)Get(whip,"lastHit")).Slot==secondSlot,
                "the main swing hits A followed by B; the actual latest hit becomes B");
            UntilFrame(context,70,()=>p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,secondSlot),
                "the actual spare swing marks the final recipient B");
            for(int i=0;i<100;i++)Frame(context,true);
            Require(p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,secondSlot) &&
                StartedItems.Count(x=>x==ItemID.ThornWhip)==1,
                "intervening hits on A cannot repeatedly erase the still-healthy spare mark on B");
            Frame(context,false);
        }

        private static void SegmentClocks(object context,object combat,object whip)
        {
            // Both marks must come from one real side projectile. Alternate
            // the last hit of the next three main swings B -> A -> B -> A.
            // A queued selection can precede actual use by a frame. Observe both.
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            var a=Spawn(0,p.Center.X+58,134);
            var b=Spawn(TargetSlot,p.Center.X+58,135);
            a.realLife=b.realLife=0;
            bool Tagged(NPC n)=>p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,n.whoAmI);
            UntilFrame(context,105,()=>Tagged(a) && Tagged(b),"each actual segment receives its own spare mark even with root slot 0");
            int initialStarts=StartedItems.Count(x=>x==ItemID.ThornWhip);
            Require(initialStarts==1 && p.selectedItem==SideSlot && ((NpcIdentity)Get(whip,"sideTarget")).Slot==b.whoAmI,
                "one real spare aimed at B supplied both marks");
            foreach(var focus in new[]{a,b,a})
            {
                b.position.X=p.Center.X+(focus==a?400:58);
                int decisions=(int)Get(whip,"Decisions");
                UntilFrame(context,85,()=>(int)Get(whip,"Decisions")>decisions,"next real main swing reaches a switch decision");
                var current=(NpcIdentity)Get(Get(whip,"current"),"Target");
                bool hasReturn=(bool)Get(whip,"HasReturn");
                bool buffered=p.selectedItemState.HasBufferedChange;
                int extraStarts=StartedItems.Count(x=>x==ItemID.ThornWhip)-initialStarts;
                Console.WriteLine("WHIP segments root=0 tick="+Main.GameUpdateCount+" target="+current.Slot+
                    " selected="+p.selectedItem+" buffered="+buffered+" hasReturn="+hasReturn+" extraSpareStarts="+extraStarts);
                Require(current.Slot==focus.whoAmI && Tagged(focus) && p.selectedItem==MainSlot &&
                    !buffered && !hasReturn && extraStarts==0,
                    "each A/B/A decision keeps the marked target and main slot without queuing or starting another spare");
            }

            // Force native eviction of the older spare by applying a third
            // real whip type. Current main is still healthy and must re-open
            // the lost side mark, regardless of the cached time.
            p.TagEffectStack.TryApplyTagToNPC(ItemID.BoneWhip,a);
            Require(!Tagged(a) && !Tagged(b),"native stack eviction removes both actual marks");
            UntilFrame(context,75,()=>StartedItems.Count(x=>x==ItemID.ThornWhip)==2,"lost stack mark triggers another side swing");
            UntilFrame(context,30,()=>Tagged(a),"original side projectile really reapplies on A");
            Require(!Tagged(b),"shared blood and the owner's buff cannot tag an untouched B");
            var shot=Main.projectile.First(q=>q.active && q.tagEffectType==ItemID.ThornWhip);
            var pinned=Get(whip,"outstanding");
            // Remove the newest mark while an older one survives. Reapplying
            // that older type must not consume two of the four clock slots.
            var other=Spawn(9,p.Center.X+400,125);
            p.TagEffectStack.TryApplyTagToNPC(ItemID.BoneWhip,other);
            p.TagEffectStack.TryApplyTagToNPC(ItemID.BlandWhip,a);
            var mainShot=new Projectile();mainShot.SetDefaults(p.inventory[MainSlot].shoot);
            mainShot.owner=p.whoAmI;mainShot.tagEffectType=ItemID.BlandWhip;
            int Missing()=> (int)Call(whip,"Remaining",p,a,(int)ItemID.ThornWhip,
                ItemID.Sets.UniqueTagEffects[ItemID.ThornWhip],Main.GameUpdateCount);
            Require(!Tagged(a) && Missing()==0,"removed type never survives public loss");
            Call(whip,"AppliedTag",mainShot,a);
            var types=((Array)Get(pinned,"Marks")).Cast<object>().Select(m=>(int)Get(m,"Type")).Where(type=>type!=0).ToArray();
            Require(types.Distinct().Count()==types.Length && types.Contains(ItemID.BlandWhip),"refresh cannot leave duplicate clocks");
            var before=Read(whip);
            // Saturate through the actual post-application port. The native
            // player owns each mark; the extra contacts are a synthetic burst.
            foreach(int slot in Enumerable.Range(10,32))
            {
                int type=slot==10?125:slot==11?126:slot==12?13:slot==13?14:135;
                var part=Spawn(slot,p.Center.X+400,type);
                part.realLife=type==135?0:-1;
                p.TagEffectStack.TryApplyTagToNPC(ItemID.ThornWhip,part);
                Call(whip,"AppliedTag",shot,part);
            }
            var work=Read(whip)-before;
            Require((int)Get(whip,"recentCount")==16 && ((Array)Get(whip,"recent")).Cast<object>().Contains(pinned) &&
                work.HitReceipts==32 && work.Decisions==0 && work.HotbarReads==0,
                "full recent list keeps outstanding recipient without hotbar or decision scans: "+work);
            Frame(context,false);
            NativeCombatCadenceChecks.Save(combat,new CombatOptions());
            Call(whip,"Poll");
            Require((int)Get(whip,"recentCount")==0 && GetOptional(whip,"outstanding")==null,"closed switch releases all retained identities");
        }

        private static void WrongTargetDoesNotCreditSpare(object context,object combat)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            var a=Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            var b=Spawn(TargetSlot+1,p.Center.X+58,NPCID.BlueSlime);
            onUse=item=>b.position.X=p.Center.X+(item.type==ItemID.ThornWhip?400:58);
            try
            {
                UntilFrame(context,150,()=>StartedItems.Count(x=>x==ItemID.ThornWhip)==2,
                    "the first miss returns to the main and retries B at the next opportunity");
                int earlierLife=a.life;
                // Let the first following main hit just A, then return to B
                // within B's 120-frame failure window.
                int mainStarts=StartedItems.Count(x=>x==ItemID.BlandWhip);
                onUse=item=>b.position.X=p.Center.X+(item.type==ItemID.ThornWhip ||
                    StartedItems.Count(x=>x==ItemID.BlandWhip)==mainStarts+1?400:58);
                for(int i=0;i<105;i++)Frame(context,true);
                Require(StartedItems.Count(x=>x==ItemID.BlandWhip)>=mainStarts+2,"main swings really revisit B after A");
                Require(a.life<earlierLife && p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,a.whoAmI) &&
                    !p.TagEffectStack.IsNPCTagged(ItemID.ThornWhip,b.whoAmI) &&
                    StartedItems.Count(x=>x==ItemID.ThornWhip)==2,
                    "two real spare swings hitting A but missing B cool down for B despite subsequent main swings hitting both");
                UntilFrame(context,115,()=>StartedItems.Count(x=>x==ItemID.ThornWhip)==3,
                    "the spare is tried again when its two-second cooldown expires");
            }
            finally {onUse=null;Frame(context,false);}
        }

        private static void RejectedHitAndReuse(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            var target=Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            var missed=Spawn(11,p.Center.X+400,NPCID.BlueSlime);
            missed.friendly=true;
            UntilFrame(context,30,()=>target.life<target.lifeMax,"a real main whip strike establishes the fallback receiver");
            var last=(NpcIdentity)Get(whip,"lastHit");
            Require(last.Slot==TargetSlot,"the accepted target identity is the real native recipient");
            var shot=Main.projectile.First(q=>q.active && ProjectileID.Sets.IsAWhip[q.type]);
            typeof(Projectile).GetMethod("Damage_PVE_Inner",Methods).Invoke(shot,
                new object[]{missed.whoAmI,missed,shot.Hitbox,1f,shot.localNPCImmunity,true});
            Require(missed.life==missed.lifeMax && last.Equals((NpcIdentity)Get(whip,"lastHit")),
                "native early return for a friendly victim cannot replace a confirmed hit");
            var replacement=Spawn(TargetSlot,p.Center.X+400,NPCID.BlueSlime);
            Require(!ReferenceEquals(target,replacement) && target.generation!=replacement.generation &&
                !p.TagEffectStack.IsNPCTagged(ItemID.BlandWhip,TargetSlot),
                "native generation reuse clears the previous occupant's public mark");
            for(int i=0;i<70;i++)Frame(context,true);
            Require(p.selectedItem==MainSlot && !StartedItems.Contains(ItemID.ThornWhip),
                "a recycled slot without a new hit is ineligible even during the same continuous hold");
            Frame(context,false);
        }

        private static void SnakeBand(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            p.armor[3].SetDefaults(ItemID.OuroborosRing);
            p.inventory[LaterSlot].TurnToAir();
            p.inventory[11].SetDefaults(ItemID.BoneWhip);
            var start=Read(whip);
            UntilFrame(context,125,()=>ExtraWhipItems.Count!=0,"original Snake Band effect emits its additional shot");
            Require(ExtraWhipItems[0]==ItemID.BoneWhip && StartedItems.All(x=>x==ItemID.BlandWhip) &&
                (Read(whip)-start).Decisions==0,
                "the original extra swing can use a bag item while automatic switching waits for a target");
            Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            UntilFrame(context,120,()=>StartedItems.Contains(ItemID.ThornWhip),
                "the additional-swing accessory does not reserve the second slot from the actual hotbar spare");
            Require(StartedItems.All(x=>x!=ItemID.BoneWhip),
                "the original extra whip from the bag never becomes a selected spare swing");
            Frame(context,false);
        }

        private static void AirAfterRelease(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            var target=Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            UntilFrame(context,30,()=>target.life<target.lifeMax,"fresh held attack establishes a real fallback");
            target.position.X=p.Center.X+400;
            Frame(context,false);
            var before=Read(whip);
            for(int i=0;i<85;i++)Frame(context,true);
            Require(p.selectedItem==MainSlot && !StartedItems.Contains(ItemID.ThornWhip) && (Read(whip)-before).Decisions==0,
                "release then a fresh held swing at air cannot inherit the previous gesture's target");
            Frame(context,false);
        }

        private static void CancelBeforeSelection(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            UntilFrame(context,100,()=>p.selectedItem==MainSlot && p.selectedItemState.HasBufferedChange && (bool)Get(whip,"HasReturn"),
                "real item-check queued a side selection which the next native update has not yet applied");
            for(int i=0;i<3;i++)
            {
                Frame(context,false);
                Require(p.selectedItem==MainSlot,"releasing before apply cancels the owned buffer without visiting the side slot");
            }
            Require(!p.selectedItemState.HasBufferedChange && !(bool)Get(Get(Get(Get(context,"Tools"),"Items"),"Ownership"),"HasUse"),
                "the cancelled original change and its matching lease both retire");
        }

        private static void RespectBlueprintInput(object context,object combat,object whip)
        {
            Begin(context,combat,true,false);
            var p=Main.LocalPlayer;
            var target=Spawn(TargetSlot,p.Center.X+58,NPCID.BlueSlime);
            var blueprint=Get(context,"Blueprint");
            var input=Get(context,"Input");
            NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return (bool)Get(blueprint,"ControlsEnabled");});
            UntilFrame(context,30,()=>target.life<target.lifeMax && p.itemAnimation>0,
                "a real main whip hit leaves an urgent secondary before the editor takes input");
            Call(blueprint,"Toggle");
            try
            {
                Require((bool)Get(blueprint,"WorldActionsBlocked"),"the real blueprint capture command owns world input");
                var before=Read(whip);
                for(int i=0;i<50;i++)Frame(context,true);
                Require(p.selectedItem==MainSlot && !p.selectedItemState.HasBufferedChange && StartedItems.Count==1 &&
                    (Read(whip)-before).Decisions==0 && (bool)Get(input,"RawMouseLeft"),
                    "blueprint capture keeps the physical press but neither native use nor auto whip switch may consume it");
            }
            finally
            {
                Call(blueprint,"Toggle");
                Frame(context,false);
                Frame(context,false);
            }
            UntilFrame(context,110,()=>StartedItems.Contains(ItemID.ThornWhip),
                "quitting the editor and releasing the held tail lets a new press use the main and spare normally");
            Frame(context,false);
        }

        private static void OwnershipAndRecovery(object context,object combat,object whip)
        {
            Begin(context,combat,true,true);
            Spawn(TargetSlot,Main.LocalPlayer.Center.X+58,NPCID.TargetDummy);
            var p=Main.LocalPlayer;
            var ownership=Get(Get(Get(context,"Tools"),"Items"),"Ownership");
            UntilFrame(context,105,()=>p.selectedItem==SideSlot && p.itemAnimation>0,
                "auto click and auto whip switch let a held Target Dummy attack actually start the spare");
            p.selectedItemState.Select(LaterSlot);
            UntilFrame(context,90,()=>p.selectedItem==LaterSlot,"manual queued selection takes priority over main-slot return");
            for(int i=0;i<50;i++)Frame(context,false);
            Require(p.selectedItem==LaterSlot && !(bool)Get(ownership,"HasUse"),"manual abort never restores the old main or retains a use lease");

            Begin(context,combat,true,false);
            Spawn(TargetSlot,Main.LocalPlayer.Center.X+58,NPCID.BlueSlime);
            p=Main.LocalPlayer;
            UntilFrame(context,105,()=>p.selectedItem==SideSlot && p.itemAnimation>0,"fault scene has a live spare use");
            var before=Read(whip);
            failNextTagQuery=true;
            for(int i=0;i<40;i++)Frame(context,true);
            Require(!failNextTagQuery && GetOptional(whip,"Error") is InvalidOperationException,
                "fault oracle actually reached the guarded product tag read during native use");
            for(int i=0;i<55;i++)Frame(context,false);
            var spent=Read(whip)-before;
            Require(p.selectedItem==MainSlot && !(bool)Get(ownership,"HasUse") && spent.Decisions<=3 && spent.HotbarReads<=30,
                "fault retires spare selection and lease with bounded further work: "+spent);
        }

        private static void Begin(object context,object combat,bool enabled,bool autoClick)
        {
            NativeCombatCadenceChecks.Save(combat,new CombatOptions());
            var p=NativeToolExecutionChecks.Reset(context,Get(context,"Tools"),Get(context,"Input"),ItemID.BlandWhip,MainSlot,MainSlot);
            p.pendingItemReuse=false;
            p.TagEffectStack=new TagEffectStack(p);
            p.ClearBuff(314);
            p.inventory[0].SetDefaults(ItemID.BlandWhip);
            p.inventory[SideSlot].SetDefaults(ItemID.ThornWhip);
            p.inventory[LaterSlot].SetDefaults(ItemID.BoneWhip);
            p.armor[3].SetDefaults(ItemID.MobiusStrip);
            if(autoClick)p.armor[4].TurnToAir();
            else p.armor[4].SetDefaults(ItemID.FeralClaws);
            StartedItems.Clear();
            ExtraWhipItems.Clear();
            if(enabled)NativeCombatCadenceChecks.Save(combat,new CombatOptions(WhipMask|(autoClick?1:0)));
            Frame(context,false);
        }

        private static NPC Spawn(int slot,float x,int type)
        {
            var npc=(NPC)typeof(NPC).GetMethod("NewNPCInstanceInSlot",Methods).Invoke(null,new object[]{slot,(byte)0});
            npc.SetDefaults(type);
            npc.active=true;
            npc.whoAmI=slot;
            npc.position=new Vector2(x,Main.LocalPlayer.Center.Y-npc.height*.5f);
            npc.life=npc.lifeMax=10000;
            npc.target=Main.myPlayer;
            return npc;
        }

        private static void Frame(object context,bool held)=>NativeCombatCadenceChecks.Step(context,held,false,0,point:AimPoint);
        private static void UntilFrame(object context,int count,Func<bool> done,string message)
        {
            for(int i=0;i<count && !done();i++)Frame(context,true);
            Require(done(),message+"; native use order "+string.Join(",",StartedItems));
        }

        private static bool SkipAchievement()=>false;
        private static void Started(Player __instance,Item __0)
        {
            if(!ReferenceEquals(__instance,Main.LocalPlayer))return;
            StartedItems.Add(__0.type);
            onUse?.Invoke(__0);
        }
        private static void Shot(Player __instance,Item __1,bool __3)
        {
            if(ReferenceEquals(__instance,Main.LocalPlayer) && !__3 && ProjectileID.Sets.IsAWhip[__1.shoot])
                ExtraWhipItems.Add(__1.type);
        }
        private static void TagQuery(TagEffectStack __instance)
        {
            if(!failNextTagQuery || !ReferenceEquals(__instance,Main.LocalPlayer.TagEffectStack))return;
            failNextTagQuery=false;
            throw new InvalidOperationException("injected automatic whip tag-read fault");
        }

        private static Work Read(object whip)=>new Work(Convert.ToInt64(Get(whip,"Decisions")),Convert.ToInt64(Get(whip,"HotbarReads")),
            Convert.ToInt64(Get(whip,"TagQueries")),Convert.ToInt64(Get(whip,"HitReceipts")));

        private struct Work
        {
            internal readonly long Decisions,HotbarReads,TagQueries,HitReceipts;
            internal Work(long decisions,long hotbarReads,long tagQueries,long hitReceipts)
            {
                Decisions=decisions;
                HotbarReads=hotbarReads;
                TagQueries=tagQueries;
                HitReceipts=hitReceipts;
            }
            internal bool IsZero=>Decisions==0 && HotbarReads==0 && TagQueries==0 && HitReceipts==0;
            public static Work operator -(Work current,Work prior)=>new Work(current.Decisions-prior.Decisions,current.HotbarReads-prior.HotbarReads,
                current.TagQueries-prior.TagQueries,current.HitReceipts-prior.HitReceipts);
            public override string ToString()=>"decisions="+Decisions+" hotbar="+HotbarReads+" tags="+TagQueries+" hits="+HitReceipts;
        }
    }
}
