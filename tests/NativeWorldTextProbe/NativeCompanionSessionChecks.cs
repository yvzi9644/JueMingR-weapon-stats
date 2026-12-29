using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.IO;
using JueMingR.Platform.Companions;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionSessionChecks
    {
        private static object borrowedProbe,borrowedToken;
        private static Player dying;
        private static bool insideBorrow;
        private static int reads;
        private static void ReadDuringDeath(Player __instance)
        {
            if(!ReferenceEquals(__instance,dying))return;
            insideBorrow=ReferenceEquals(Main.LocalPlayer,__instance);reads++;
            borrowedToken=Get(borrowedProbe,"SessionIdentity");
        }
        private static bool SkipCosmetic(){return false;}
        private static CompanionProfile Profile(object host,Guid id)
        {return ((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Single(p=>p.Id==id);}
        private static void Saved(object host,Guid id)
        {NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return (bool)Call(Get(host,"profiles"),"IsSaved",id);});}
        private static void Recall(object host,Guid id)
        {Require((bool)Call(host,"Recall",id),"session fixture recall accepted");NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return !(bool)Call(host,"IsJoined",id);});}
        private static object ManualRecallControl(object context,object host,Guid id)
        {
            var window=Get(Get(context,"Shell"),"CompanionUi");
            var existing=((IEnumerable)Get(window,"controls")).Cast<object>().FirstOrDefault(control=>
                Equals(GetOptional(control,"ProfileId"),id) &&
                ((bool)GetOptional(control,"ManualRecall") || (bool)GetOptional(control,"ManualRevive")));
            if(existing!=null)return existing;
            object priorSelected=Get(window,"selected");
            Set(window,"selected",id);
            try
            {
                var rectType=window.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.F5Rect",true);
                var rect=Activator.CreateInstance(rectType,BindingFlags.Instance|BindingFlags.NonPublic,null,
                    new object[]{20f,20f,80f,24f},null);
                var control=Call(window,"ManualRecallButton","manual-wormhole",Profile(host,id),rect);
                // RefreshDynamicPresentation operates on the live control set.
                // Keep this native fixture control in that set so the test
                // exercises the same action refresh path as the visible UI.
                ((IList)Get(window,"controls")).Add(control);
                return control;
            }
            finally { Set(window,"selected",priorSelected); }
        }
        private static void ManualRecallInput(object window,Vector2 point,bool left)
        {
            var button=left?Microsoft.Xna.Framework.Input.ButtonState.Pressed:Microsoft.Xna.Framework.Input.ButtonState.Released;
            Terraria.GameInput.PlayerInput.MouseInfo=new Microsoft.Xna.Framework.Input.MouseState((int)point.X,(int)point.Y,0,button,
                Microsoft.Xna.Framework.Input.ButtonState.Released,Microsoft.Xna.Framework.Input.ButtonState.Released,
                Microsoft.Xna.Framework.Input.ButtonState.Released,Microsoft.Xna.Framework.Input.ButtonState.Released);
            Call(window,"ProcessLayoutInput",true,new Microsoft.Xna.Framework.Input.KeyboardState(),point,
                Matrix.Identity,new Vector2(1280,900),true,0);
        }
        private static void Step(object context,Player a,Player b)
        {
            NativeQuickItemChecks.BeginWorldStep();Call(context,"UpdateRuntime");a.Update(a.whoAmI);b.Update(b.whoAmI);Call(context,"UpdateRuntime");
        }
        internal static void Run(object context)
        {Scenario(context,null);}
        internal static void Journey(object context,ProbeGraphics graphics)
        {
            // Reuse the original Journey UI startup, not a forged Enabled flag
            // or a skipped Open callback. This entry owns real GPU resources.
            NativeJourneyUiChecks.PrepareNativeMenu(graphics);
            // Main.Initialize loads the embedded native sacrifice TSV before
            // research/menu activation. The graphics-only helper does not own
            // that startup stage; reuse it without inventing research entries.
            var catalog=Terraria.GameContent.Creative.CreativeItemSacrificesCatalog.Instance;
            if(catalog.SacrificeCountNeededByItemId.Count==0)catalog.Initialize();
            Require(catalog.SacrificeCountNeededByItemId.Count>0,"original embedded native research catalog is available before Journey activation");
            var access=Get(context,"hiddenAccess");
            for(int i=0;i<5 && !(bool)Get(access,"IsUnlocked");i++)Call(access,"TryCompleteTitleClick",(long)(100*i),(long)(1000+i));
            var journey=Get(context,"Journey");
            // The production activation deliberately reports a bounded player
            // message after catching native errors. Observe original exceptions
            // only during this one game-thread fixture call, without replacing
            // its catch, admission or result; always detach the temporary sink.
            int thread=System.Threading.Thread.CurrentThread.ManagedThreadId;
            EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> trace=(sender,args)=>
            {if(System.Threading.Thread.CurrentThread.ManagedThreadId==thread)Console.Error.WriteLine("COMPANION-JOURNEY activation native exception: "+args.Exception);};
            bool enabled;
            AppDomain.CurrentDomain.FirstChanceException+=trace;
            try {enabled=(bool)Call(journey,"SetEnabled",true);}
            finally {AppDomain.CurrentDomain.FirstChanceException-=trace;}
            Require(enabled,"real Journey activates before AI death: "+GetOptional(journey,"LastFailure"));
            try {Scenario(context,journey);}finally{Call(journey,"SetEnabled",false);}
        }
        private static void Scenario(object context,object journey)
        {
            // The graphical Journey caller has already completed this exact
            // native startup before FullInput. TileObjectData is then locked;
            // replaying its initializer is neither a world frame nor legal.
            // The independently launched CPU leaf still owns its one startup.
            if(journey==null)NativeCombatAimChecks.Initialize();
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player),"Spawn"),HarmonyPatchType.Prefix,"JueMingR.Tests.QuickItemOutlets");
            Main.spawnTileX=60;Main.spawnTileY=58;Main.leftWorld=Main.topWorld=0;Main.rightWorld=Main.maxTilesX*16;Main.bottomWorld=Main.maxTilesY*16;
            for(int x=2;x<118;x++){Main.tile[x,60].active(true);Main.tile[x,60].type=TileID.Stone;}
            var host=Get(context,"Companions");var profiles=Get(host,"profiles");
            var human=Main.ActivePlayerFileData.Player;var world=Main.ActiveWorldFileData;int humanTeam=human.team;
            var isolation=new Harmony("JueMingR.Tests.CompanionPublicSession");
            foreach(string name in new[]{"HandleSpecialEvent","HandleMining","HandleRunning"})isolation.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper),name),prefix:new HarmonyMethod(typeof(NativeCompanionSessionChecks),nameof(SkipCosmetic)));
            // This proof exercises real human Hurt/death and session edges. It
            // does not initialize or claim the unrelated human map/file writer.
            isolation.Patch(AccessTools.Method(typeof(WorldGen),"saveToonWhilePlaying"),prefix:new HarmonyMethod(typeof(NativeCompanionSessionChecks),nameof(SkipCosmetic)));
            isolation.Patch(AccessTools.Method(typeof(Player),"KillMe"),prefix:new HarmonyMethod(typeof(NativeCompanionSessionChecks),nameof(ReadDuringDeath)){priority=Priority.Last});
            Guid first=Guid.Empty,second=Guid.Empty;
            try
            {
                NativeCompanionCoreLifecycleChecks.PrepareHuman();
                NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return (bool)Get(profiles,"Ready");});
                string prefix=journey==null?"公共时序":"旅行时序";
                Require((bool)Call(host,"Create",prefix+"甲") && (bool)Call(host,"Create",prefix+"乙"),"two independent real profiles created");
                NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);var published=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().ToArray();return published.Any(p=>p.Name==prefix+"甲") && published.Any(p=>p.Name==prefix+"乙");});
                first=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Single(p=>p.Name==prefix+"甲").Id;
                second=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Single(p=>p.Name==prefix+"乙").Id;Saved(host,first);Saved(host,second);
                if(journey==null)NativeCompanionUiChecks.ProfileHotkeys(context,first,second);
                Require((bool)Call(host,"SetTeam",first,2),"offline team modifies latest native archive without joining");Saved(host,first);
                Require((bool)Call(host,"Join",first) && (bool)Call(host,"Join",second),"both real actors join");
                var a=(Player)Call(host,"GetBody",first);var b=(Player)Call(host,"GetBody",second);
                Require(a.team==2 && human.team==humanTeam,"saved native team survives offline edit and join without changing human");
                foreach(Guid id in new[]{first,second}){var behavior=Profile(host,id).Behavior;behavior.Follow=false;behavior.AttackEnabled=false;Call(host,"SetBehavior",id,behavior);}
                a.inventory[12].SetDefaults(ItemID.WoodenBow);a.inventory[12].Prefix(PrefixID.Demonic);
                int held=a.selectedItem;
                Require((bool)Call(host,"TrySetMainWeapons",first,(long)Get(host,"CreationSessionToken"),(long)Call(host,"ActivationGeneration",first),
                    Profile(host,first).DataEpoch,a,new[]{new CompanionWeaponPreference(a.inventory[12].type,a.inventory[12].prefix,12)}) && a.selectedItem==held,
                    "commit saves one real item preference without changing the held native item");Saved(host,first);
                var preference=Profile(host,first).Behavior;preference.AllowNurse=false;Call(host,"SetBehavior",first,preference);
                Require(Profile(host,first).Behavior.MainWeapons.Single().SlotHint==12 && Profile(host,first).Behavior.AutoRespawn,"cloned setting edit preserves major weapon and respawn default");
                borrowedProbe=Get(Get(context,"DeathRecords"),"probe");var token=Get(borrowedProbe,"SessionIdentity");
                var runtime=Get(Get(context,"runtime"),"SharedRuntime");var generation=Get(runtime,"Generation");
                dying=a;reads=0;borrowedToken=null;insideBorrow=false;
                a.immune=false;a.immuneTime=0;Array.Clear(a.hurtCooldowns,0,a.hurtCooldowns.Length);
                a.Hurt(PlayerDeathReason.ByCustomReason("isolated AI Hurt public runtime"),99999,0);
                Require(a.dead && reads==1 && insideBorrow && ReferenceEquals(token,borrowedToken),"actual Hurt to KillMe reads stable human token inside AI identity scope");
                Call(context,"UpdateRuntime");
                Require(ReferenceEquals(token,Get(borrowedProbe,"SessionIdentity")) && Equals(generation,Get(runtime,"Generation")) && Call(host,"Owned",b)!=null && ReferenceEquals(Main.ActivePlayerFileData.Player,human),"public runtime after AI death preserves human generation and other actor");
                if(journey!=null)Require((bool)Get(journey,"IsActive"),"AI death/public update does not stop the already active real Journey session");
                int frames=0;for(;frames<2400 && a.dead;frames++)Step(context,a,b);
                Require(!a.dead && a.inventory[12].type==ItemID.WoodenBow && Profile(host,first).Behavior.MainWeapons.Single().SlotHint==12,
                    "original death and automatic spawn retain an existing preferred weapon without replacing items");
                Recall(host,first);Require((bool)Call(host,"Join",first),"saved preference survives body rejoin");a=(Player)Call(host,"GetBody",first);
                Require(Profile(host,first).Behavior.MainWeapons.Single().Type==ItemID.WoodenBow && a.inventory[12].type==ItemID.WoodenBow && a.team==2,
                    "new native body restores preference and saved native team");
                var off=Profile(host,first).Behavior;off.AutoRespawn=false;Call(host,"SetBehavior",first,off);
                dying=a;a.immune=false;a.immuneTime=0;Array.Clear(a.hurtCooldowns,0,a.hurtCooldowns.Length);a.Hurt(PlayerDeathReason.ByCustomReason("isolated disabled auto respawn"),99999,0);
                int timer=a.respawnTimer;
                string remaining=(string)Call(host,"RespawnStatus",first);
                Require(timer>60 && remaining=="还剩 "+((timer+59)/60)+" 秒","disabled auto respawn projects its actual rounded-up native countdown");
                for(int i=0;i<60;i++)Step(context,a,b);
                Require(a.dead && a.respawnTimer<timer && (string)Call(host,"RespawnStatus",first)!=remaining,"real death timer decrements and refreshes while auto-respawn is disabled");
                for(int i=0;i<timer+2;i++)Step(context,a,b);
                Require(a.dead && a.respawnTimer==0 && (string)Call(host,"RespawnStatus",first)=="","disabled auto respawn advances to zero without artificial spawn or an obsolete header");
                Saved(host,first);Recall(host,first);Require((bool)Call(host,"Join",first),"dead auto-off body can rejoin its actual archive");a=(Player)Call(host,"GetBody",first);
                Require(a.dead && !Profile(host,first).Behavior.AutoRespawn && a.inventory[12].type==ItemID.WoodenBow,"recall/rejoin preserves real death, preference and resource ownership");
                var on=Profile(host,first).Behavior;on.AutoRespawn=true;Call(host,"SetBehavior",first,on);Step(context,a,b);
                Require(!a.dead && Profile(host,first).Behavior.MainWeapons.Single().SlotHint==12,"re-enabling continues the existing zero timer and retains a valid preference");
                var manual = Profile(host,second).Behavior; manual.AutoRespawn=false; Call(host,"SetBehavior",second,manual);
                b.immune=false;b.immuneTime=0;Array.Clear(b.hurtCooldowns,0,b.hurtCooldowns.Length);
                b.Hurt(PlayerDeathReason.ByCustomReason("isolated manual revive button"),99999,0);
                Require(b.dead && !manual.AutoRespawn,"second actor death fixture keeps automatic respawn disabled");
                object[] reviveState={second,null,null};
                Require((bool)Call(host,"ManualReviveState",reviveState) && !(bool)reviveState[1] &&
                    (string)reviveState[2]=="还剩 "+((b.respawnTimer+59)/60)+" 秒",
                    "manual revive control is disabled with the exact live countdown");
                long activation=(long)Call(host,"ActivationGeneration",second),epochSecond=Profile(host,second).DataEpoch;
                int ownerWormholes=human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack);
                int companionWormholes=b.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack);
                Require(!(bool)Call(host,"TryManualRevive",second,(long)Get(host,"CreationSessionToken"),activation,epochSecond,b) && b.dead,
                    "manual revive rejects an early click without changing the dead body");
                int reviveTimer=b.respawnTimer;
                for(int i=0;i<reviveTimer+2;i++)Step(context,a,b);
                reviveState=new object[]{second,null,null};
                Require(b.dead && b.respawnTimer==0 && (bool)Call(host,"ManualReviveState",reviveState) && (bool)reviveState[1],
                    "the manual revive control becomes available only after the original timer reaches zero");
                activation=(long)Call(host,"ActivationGeneration",second);
                var shell=Get(context,"Shell");
                var window=Get(shell,"CompanionUi");
                object priorUiSelection=Get(window,"selected");
                Call(window,"Close");NativeToolsUiChecks.Mouse(Vector2.Zero,false);
                Call(window,"Toggle",Get(Get(Get(shell,"State"),"Layout"),"Viewport"));
                Set(window,"selected",second);Set(window,"page",1);Call(window,"Invalidate");
                Call(window,"PrepareLayout",Matrix.Identity,new Vector2(1280,900));
                var actionTab=((IEnumerable)Get(window,"controls")).Cast<object>().Single(control=>
                    ((string)Get(control,"Key")).StartsWith("configuration-action/",StringComparison.Ordinal));
                var tabPoint=NativeToolsUiChecks.Point(Get(actionTab,"Rect"));
                ManualRecallInput(window,tabPoint,false);ManualRecallInput(window,tabPoint,true);ManualRecallInput(window,tabPoint,false);
                Call(window,"PrepareLayout",Matrix.Identity,new Vector2(1280,900));
                Require(((IEnumerable)Get(window,"controls")).Cast<object>().Any(control=>
                    Equals(GetOptional(control,"ProfileId"),second) && (bool)GetOptional(control,"ManualRevive")),
                    "Action pane supplies a real revive control");
                var pressedRevive=ManualRecallControl(context,host,second);
                Call(window,"RefreshDynamicPresentation");
                var actionRect=Get(pressedRevive,"Rect");
                var actionPoint=new Vector2((float)Get(actionRect,"X")+5,(float)Get(actionRect,"Y")+5);
                string reviveKey=(string)Get(pressedRevive,"Key");
                long reviveVersion=(long)Get(pressedRevive,"ActionVersion");
                var staleRevive=(Action)Get(pressedRevive,"Execute");
                Require((bool)Get(pressedRevive,"ManualRevive") && (bool)Get(pressedRevive,"ManualActionMode") &&
                    (string)Get(pressedRevive,"Hint")=="点击复活", "the prepared ready action shows the revive prompt");
                ManualRecallInput(window,actionPoint,false);ManualRecallInput(window,actionPoint,true);
                Require((bool)Get(window,"Captured"),"native mouse-down arms the visible revive action through CompanionWindow input dispatch");
                var drainingActor=Call(host,"Owned",b);
                Call(host,"NotifyFishUnconfirmed",drainingActor);
                Call(window,"RefreshNotice");
                Call(window,"ShowNotice","当前按钮反馈");
                Call(window,"RefreshNotice");
                Require((string)Get(window,"displayedNotice")=="当前按钮反馈" &&
                    !(bool)Call(window,"CanDisplayFishNotice") && Call(host,"PendingFishNotice")!=null,
                    "the existing short notice keeps its full slot ahead of an unread storage result");
                Call(host,"FishNoticeDisplayed",Call(host,"PendingFishNotice"));
                Set(drainingActor,"RecallAfterItemReceipt",true);
                try
                {
                    Call(window,"RefreshDynamicPresentation");
                    ManualRecallInput(window,actionPoint,false);
                    reviveState=new object[]{second,null,null};
                    Require((bool)Call(host,"ManualReviveState",reviveState) && !(bool)reviveState[1] && b.dead &&
                        !(bool)Call(host,"TryManualRevive",second,(long)Get(host,"CreationSessionToken"),activation,epochSecond,b) &&
                        b.dead && !(bool)Get(window,"Captured"), "a held revive cannot cross receipt retirement");
                }
                finally {Set(drainingActor,"RecallAfterItemReceipt",false);}
                Call(window,"RefreshDynamicPresentation");
                ManualRecallInput(window,actionPoint,false);ManualRecallInput(window,actionPoint,true);
                Require((bool)Get(window,"Captured"),"after the drain control the healthy action can be armed again");
                Require((bool)Call(host,"TryManualRevive",second,(long)Get(host,"CreationSessionToken"),activation,epochSecond,b) &&
                    !b.dead && !Profile(host,second).Behavior.AutoRespawn &&
                    human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==ownerWormholes &&
                    b.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==companionWormholes,
                    "explicit button action invokes the existing death-revive spawn without enabling auto-respawn or spending wormholes");
                b.position=human.position+new Vector2(300,0);
                Vector2 beforeStaleRelease=b.position;
                Call(window,"RefreshDynamicPresentation");
                ManualRecallInput(window,actionPoint,false);
                pressedRevive=ManualRecallControl(context,host,second);
                actionRect=Get(pressedRevive,"Rect");actionPoint=new Vector2((float)Get(actionRect,"X")+5,(float)Get(actionRect,"Y")+5);
                string recallKey=(string)Get(pressedRevive,"Key");
                long recallVersion=(long)Get(pressedRevive,"ActionVersion");
                Require(!(bool)Get(pressedRevive,"ManualRevive") && !(bool)Get(pressedRevive,"ManualActionMode") &&
                    recallKey!=reviveKey && recallVersion>reviveVersion,
                    "release dispatch refreshes revive-to-recall mode and increments the visible action version");
                Require(b.position==beforeStaleRelease && human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==ownerWormholes,
                    "release of the retired revive gesture does not invoke an eligible ordinary recall");
                Require(!(bool)Get(window,"Captured"),"release dispatch retires the held revive gesture");
                object[] recallAdmission={second,null};
                Require((bool)Call(host,"QueryManualRecall",recallAdmission) && (string)Get(pressedRevive,"Hint")=="传送AI到玩家",
                    "the current recall mode has a safe destination and the normal hover: "+recallAdmission[1]);
                var priorRecallFeedback=Get(host,"ManualRecallFeedback");int staleRecallFeedback=0;
                Set(host,"ManualRecallFeedback",new Action<Guid,string,bool>((_,__,___)=>staleRecallFeedback++));
                try { staleRevive(); }
                finally { Set(host,"ManualRecallFeedback",priorRecallFeedback); }
                Require(!b.dead && b.position==beforeStaleRelease && staleRecallFeedback==0 &&
                    human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==ownerWormholes,
                    "a stale revive delegate cannot become a recall when the body has already revived");
                ManualRecallInput(window,actionPoint,false);ManualRecallInput(window,actionPoint,true);ManualRecallInput(window,actionPoint,false);
                Require(human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==ownerWormholes &&
                    b.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==companionWormholes && b.teleportStyle==3 &&
                    Vector2.Distance(b.position,human.position)<Vector2.Distance(beforeStaleRelease,human.position),
                    "a fresh press/release performs the native recall without changing either inventory");
                b.position=beforeStaleRelease;
                Call(window,"RefreshDynamicPresentation");
                var staleRecall=(Action)Get(pressedRevive,"Execute");
                long heldRecallVersion=(long)Get(pressedRevive,"ActionVersion");
                ManualRecallInput(window,actionPoint,false);ManualRecallInput(window,actionPoint,true);
                Require((bool)Get(window,"Captured"),"a fresh eligible recall is held when the body dies");
                b.immune=false;b.immuneTime=0;Array.Clear(b.hurtCooldowns,0,b.hurtCooldowns.Length);
                b.Hurt(PlayerDeathReason.ByCustomReason("manual action mode changes while pressed"),99999,0);
                b.respawnTimer=0;
                reviveState=new object[]{second,null,null};
                Require((bool)Call(host,"ManualReviveState",reviveState) && (bool)reviveState[1],
                    "the real dead-body state exposes the revive mode before release");
                Call(window,"RefreshDynamicPresentation");
                ManualRecallInput(window,actionPoint,false);
                pressedRevive=ManualRecallControl(context,host,second);
                actionRect=Get(pressedRevive,"Rect");actionPoint=new Vector2((float)Get(actionRect,"X")+5,(float)Get(actionRect,"Y")+5);
                string reviveAgainKey=(string)Get(pressedRevive,"Key");
                long reviveAgainVersion=(long)Get(pressedRevive,"ActionVersion");
                Require((bool)Get(pressedRevive,"ManualRevive") && (bool)Get(pressedRevive,"ManualActionMode") &&
                    reviveAgainKey!=recallKey && reviveAgainVersion>heldRecallVersion && (string)Get(pressedRevive,"Hint")=="点击复活",
                    "release dispatch refreshes recall-to-revive mode and retires the held version");
                Require(b.dead && human.inventory.Where(item=>item.type==ItemID.WormholePotion).Sum(item=>item.stack)==ownerWormholes,
                    "release of the retired recall gesture leaves the actor dead");
                Require(!(bool)Get(window,"Captured"),"release dispatch retires the held recall gesture");
                staleRecall();
                Require(b.dead && b.respawnTimer==0,
                    "a stale recall press cannot revive when the actor dies before release");
                activation=(long)Call(host,"ActivationGeneration",second);
                Require((bool)Get(pressedRevive,"ManualRevive") && (bool)Get(pressedRevive,"Enabled"),
                    "the current revive action is visible and enabled after the retired recall release");
                ManualRecallInput(window,actionPoint,false);ManualRecallInput(window,actionPoint,true);
                Require((bool)Get(window,"Captured"),"a fresh mouse-down arms the current revive action");
                ManualRecallInput(window,actionPoint,false);
                Require(!b.dead,"a fresh release invokes the current manual revive action");
                Require(!Profile(host,second).Behavior.AutoRespawn,
                    "the current manual revive action does not enable automatic respawn");
                var postReviveControl=ManualRecallControl(context,host,second);
                Require(reviveAgainVersion>reviveVersion && (long)Get(postReviveControl,"ActionVersion")>reviveAgainVersion,
                    "both native mode transitions receive strictly increasing action versions");
                Set(window,"selected",priorUiSelection);
                a.inventory[49]=a.inventory[12];a.inventory[12]=new Item();
                var live=Call(host,"Owned",a);
                Call(host,"CaptureActorState",live,null,null);
                Require(Profile(host,first).Behavior.MainWeapons.Single().SlotHint==49,"same item moved within the real bag maps to its new slot");
                a.inventory[49].SetDefaults(ItemID.DirtBlock);Call(host,"CaptureActorState",live,null,null);
                Require(Profile(host,first).Behavior.MainWeapons.Length==0,"a material replacing the only copy retires the removed preference");
                var beforeHuman=Get(borrowedProbe,"SessionIdentity");human.immune=false;human.immuneTime=0;Array.Clear(human.hurtCooldowns,0,human.hurtCooldowns.Length);
                human.Hurt(PlayerDeathReason.ByCustomReason("isolated actual human death"),99999,0);Call(context,"UpdateRuntime");
                Require(human.dead && ReferenceEquals(beforeHuman,Get(borrowedProbe,"SessionIdentity")) && Equals(generation,Get(runtime,"Generation")),"actual classic human death alone is not a new character session");
                CheckCommandsDuringOwnerDeath(context,host,first,a,b,human);
                long oldActivation=(long)Call(host,"ActivationGeneration",first),oldSession=(long)Get(host,"CreationSessionToken");
                long epoch=Profile(host,first).DataEpoch;
                Main.ActiveWorldFileData=new WorldFileData(System.IO.Path.Combine(Terraria.Program.SavePath,"real-world-change.wld"),false){UniqueId=Guid.NewGuid(),WorldId=8221,CreationTime=DateTime.UtcNow};
                Call(context,"UpdateRuntime");
                Require(!ReferenceEquals(beforeHuman,Get(borrowedProbe,"SessionIdentity")) && !Equals(generation,Get(runtime,"Generation")) && Call(host,"Owned",b)==null,"actual world identity edge still ends old actors and creates a new generation");
                if(journey!=null)Require(!(bool)Get(journey,"IsActive"),"true world change still ends old Journey ownership");
                NativeQuickItemChecks.Until(()=>
                {
                    Call(context,"UpdateRuntime");
                    return !(bool)Call(host,"IsJoined",first) && (bool)Call(profiles,"IsSaved",first);
                });
                Require((bool)Call(host,"Join",first),"normal world retirement saves deployed actor and allows a fresh join without manual recall");
                var returned=(Player)Call(host,"GetBody",first);
                Require(!ReferenceEquals(a,returned) && oldActivation!=(long)Call(host,"ActivationGeneration",first) &&
                    !(bool)Call(host,"WeaponSelectionCurrent",first,oldSession,oldActivation,epoch,a) &&
                    Profile(host,first).Behavior.MainWeapons.Single().SlotHint==24 && returned.inventory[23].stack==1,
                    "current activation keeps the saved item result and preference while rejecting the previous world's draft");
                Console.WriteLine("PASS native Hurt/KillMe -> public UpdateRuntime -> respawn, human identity/world counterexamples, auto-off/countdown/re-enable and saved weapon preference/native team; JourneyActive="+(journey!=null)+" nativeFrames="+frames+"; human disk writer intentionally excluded, no installed-game/Steam/FPS claim.");
            }
            finally
            {
                borrowedProbe=null;dying=null;Main.ActiveWorldFileData=world;
                Call(host,"OnSessionEnded");isolation.UnpatchAll(isolation.Id);
            }
        }

        private static void CheckCommandsDuringOwnerDeath(object context,object host,Guid id,Player body,Player other,Player human)
        {
            var settings=Profile(host,id).Behavior;
            settings.HealthRecoveryEnabled=false;settings.AllowNurse=false;
            Require((bool)Call(host,"SetBehavior",id,settings),"owner death still allows teammate behavior configuration");
            body.inventory[23].SetDefaults(ItemID.HealingPotion);body.inventory[23].stack=2;
            body.inventory[24].SetDefaults(ItemID.CopperShortsword);
            body.statLife=40;body.potionDelay=0;
            var gesture=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture",true);
            Require(!(bool)Call(host,"ItemGesture",id,false,CompanionInventoryArea.Inventory,23,Enum.Parse(gesture,"Left")),
                "dead human cannot drag the teammate's real inventory into a transfer");
            Require((bool)Call(host,"UseItemOnce",id,CompanionInventoryArea.Inventory,23),"dead human can request a living teammate's eligible potion");
            for(int i=0;i<4;i++)Step(context,body,other);
            Require(human.dead && body.statLife>40 && body.inventory[23].stack==1 &&
                human.inventory.All(item=>item?.type!=ItemID.HealingPotion),"actual teammate QuickHeal consumes exactly one owned potion while human remains dead");
            int held=body.selectedItem;
            Require((bool)Call(host,"TrySetMainWeapons",id,(long)Get(host,"CreationSessionToken"),(long)Call(host,"ActivationGeneration",id),
                Profile(host,id).DataEpoch,body,new[]{new CompanionWeaponPreference(ItemID.CopperShortsword,body.inventory[24].prefix,24)}) && body.selectedItem==held,
                "dead human can save the teammate's main weapon preference without changing what either holds");
        }
    }
}
