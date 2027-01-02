using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using JueMingR.Features.QuickItems;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeQuickItemChecks
    {
        private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
        private static int recalls;
        private static double predictionCodeMs;
        internal static int Recalls {get{return recalls;}}
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Run(Action<object> visual=null, bool coins=false, bool about=false, bool recovery=false, bool processing=false, bool shortFeedback=false,string candidateAssembly=null,string predictionHostHash=null,string candidatePackageId=null,bool exactPredictionComparison=false,Action<object> initializeRuntime=null)
        {
            RequireHostIdentity(IntPtr.Size==4,"G05 native fixture must use .NET Framework x86");
            Program.RequireOriginalGame(typeof(Main).Assembly, exactPredictionComparison);
            var assembly=Assembly.LoadFrom(candidateAssembly??Path.Combine(Program.Repository,"artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll"));
            using(var bytes=File.OpenRead(assembly.Location))using(var hash=System.Security.Cryptography.SHA256.Create())
                Console.WriteLine("TESTED-HOST path="+assembly.Location+" sha256="+BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","")+" invocation="+(Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT")==null?"explicit-specialist":"formal-current"));
            if(candidateAssembly!=null)Console.WriteLine("Explicit historical candidate: "+assembly.Location+" MVID="+assembly.ManifestModule.ModuleVersionId);
            Initialize();
            string root=Path.Combine(Terraria.Program.SavePath,"composition");Directory.CreateDirectory(root);
            Main.ActivePlayerFileData=new Terraria.IO.PlayerFileData(Path.Combine(root,"fixture.plr"),false){Player=Main.LocalPlayer};
            Main.ActiveWorldFileData=new Terraria.IO.WorldFileData(Path.Combine(root,"fixture.wld"),false){UniqueId=Guid.NewGuid()};
            // Package delivery must exercise the real manifest profile. The
            // historical synthetic profile remains only for ordinary fixtures.
            string packageId=candidatePackageId??((processing || predictionHostHash!=null?"continuous-processing-":recovery?"recovery-buffs-services-":about?"about-help-feedback-":coins?"coin-deposit-":"favorite-quick-items-")+new string('5',40));
            object context=Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker").GetNestedType("PostfixContext",Flags),Flags,null,
                predictionHostHash==null?new object[]{packageId,Path.Combine(root,"evidence.txt"),root}:new object[]{packageId,Path.Combine(root,"evidence.txt"),root,predictionHostHash,exactPredictionComparison},null);
            var isolation=new Harmony("JueMingR.Tests.QuickItemOutlets");
            var inputHooks=new Harmony("JueMingR.Tests.QuickInput");
            try
            {
                // Only final effects unrelated to selection/use are intercepted.
                // The native ItemCheck, timers and selectedItemState remain real.
                Patch(isolation,typeof(Player).GetMethod("Spawn",Flags,null,new[]{typeof(PlayerSpawnContext)},null),nameof(Recall));
                Patch(isolation,typeof(Item).GetMethod("GetDrawHitbox",Flags,null,new[]{typeof(int),typeof(Player)},null),nameof(DrawHitbox));
                Patch(isolation,typeof(NetMessage).GetMethod("SendPacket",Flags),nameof(NoNetwork));
                // Headless processing preserves the native roll/payment; only
                // its final cosmetic particle dispatch needs a graphics sink.
                if(processing)Patch(isolation,typeof(Terraria.GameContent.Drawing.ParticleOrchestrator).GetMethod("RequestParticleSpawn",Flags),nameof(NoParticles));
                predictionCodeMs=0;
                var codePreparation=assembly.GetType("JueMingR.TerrariaHost.Combat.NpcPredictionSource").GetMethod("PrepareRollingCode",Flags);
                if(codePreparation!=null)isolation.Patch(codePreparation,prefix:new HarmonyMethod(typeof(NativeQuickItemChecks),nameof(BeforePredictionCode)),postfix:new HarmonyMethod(typeof(NativeQuickItemChecks),nameof(AfterPredictionCode)));
                var compositionClock=System.Diagnostics.Stopwatch.StartNew();
                // A first-handoff fault must enter the real owner before any
                // successful InitializeRuntime baseline. The override remains
                // inside this fixture's original cleanup; normal calls retain
                // the complete initialization and input preparation below.
                if(initializeRuntime!=null){initializeRuntime(context);visual?.Invoke(context);return;}
                Call(context,"InitializeRuntime",true);
                Console.WriteLine("COMPOSITION initialization-ms="+compositionClock.Elapsed.TotalMilliseconds.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" code-prepare-ms="+predictionCodeMs.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" exact-comparison="+exactPredictionComparison);
                if(candidatePackageId!=null)
                {
                    Require((string)Get(context,"PackageId")==candidatePackageId,"Actual manifest package identity reaches Host composition.");
                    foreach(string capability in new[]{"Tools","Fishing","Combat","CombatObservation","Processing","Recovery","QuickItems","KeepFavorited","CoinDeposit","ShortFeedback","Shell"})
                        Require(GetOptional(context,capability)!=null,"Actual package composition retains "+capability+": "+candidatePackageId);
                    var light=assembly.GetType("JueMingR.TerrariaHost.Combat.Prediction.AimLightTrace");
                    if(assembly.GetType("JueMingR.TerrariaHost.Combat.Prediction.AimLightLog")!=null && Environment.GetEnvironmentVariable("JUEMINGR_AIM_LIGHT_OFF")!="1")
                        Require(light.GetField("log",Flags).GetValue(null)!=null,"Actual diagnostic Host composition attaches the light recorder.");
                    Console.WriteLine("PACKAGE composition="+candidatePackageId+" complete=true");
                }
                Call(context,"InstallInformationSources");
                Require((bool)Get(Get(context,"InformationReadiness"),"Installed"),"full G05 profile installs prior information source hooks");
                foreach(string layer in new[]{"Browser","Footprints","Information","Guidance","WorldObjects","WorldTargets","Labels"})Require(GetOptional(context,layer)!=null,"full G05 composition retains "+layer);
                object quick=Get(context,"QuickItems"), use=Get(quick,"Use"), input=Get(context,"Input"), shell=Get(context,"Shell");
                var inputType=assembly.GetType("JueMingR.TerrariaHost.Input.HostInputHooks");
                var inputTargets=(MethodInfo[])inputType.GetMethod("Resolve",Flags).Invoke(null,new object[]{typeof(Main).Assembly});
                Require(inputTargets.Length==5,"five exact shared input seams, including native mapping provenance");
                inputType.GetMethod("Install",Flags).Invoke(null,new object[]{inputHooks,inputTargets,input});
                Require((bool)Get(quick,"Available"),"production quick hooks installed: "+GetOptional(quick,"SetupError"));
                var settings=(QuickItemSettings)Get(quick,"Settings");var keys=Get(shell,"hotkeys");var bindings=(HotkeyBindings)Get(keys,"Bindings");
                Until(()=>{Call(context,"UpdateRuntime");bindings.Poll();return settings.Loaded && bindings.Loaded;});
                Require(!settings.Enabled && !settings.KeepFavorited && settings.Current.Entries.Count==0,"full profile defaults off with empty entries");
                Set(input,"gameWindow",(Func<IntPtr>)(()=>new IntPtr(1)));Set(input,"foregroundWindow",(Func<IntPtr>)(()=>new IntPtr(1)));
                Set(input,"ReadOnlyKeyboardSource",(Func<KeyboardState>)(()=>Main.keyState));
                Set(shell,"LayersReady",true);Set(Get(shell,"State"),"Ready",true);
                Sample(input,new Keys[0]);Sample(input,new Keys[0]);
                if(shortFeedback){visual?.Invoke(context);return;}
                if(processing)
                {
                    NativeProcessingChecks.Run(context);
                    if(visual!=null)visual(context);
                    else NativeProcessingGestureChecks.LocalFailure(context);
                    return;
                }
                if(recovery){NativeRecoveryChecks.Run(context);visual?.Invoke(context);return;}
                var entry=new QuickItemEntry("0123456789abcdef0123456789abcdef",50,QuickItemMode.Use,true,true);string reason;
                Require(settings.TryChange(new QuickItemDocument(false,true,new[]{entry}),entry.Id,out reason),"isolated entry commit admitted: "+reason);
                Until(()=>{Call(quick,"Poll");return !settings.Busy;});
                HotkeyChord chord;Require(HotkeyChord.TryParse("J",out chord,out reason),"test chord");long command;
                Require(bindings.TrySet(entry.ActionId,chord,null,out command,out reason),"shared binding save");Until(()=>{bindings.Poll();return !bindings.Busy;});
                var player=Main.LocalPlayer;player.inventory[2].SetDefaults(3507);player.inventory[17].SetDefaults(50);player.selectedItemState.Select(2);player.selectedItemState.Update();
                Item[] before=player.inventory.ToArray();recalls=0;
                Sample(input,new[]{Keys.J,Keys.W});Call(shell,"ProcessInput");
                Require((bool)Get(use,"Active"),"real shared shell dispatch admitted main-bag item: "+GetOptional(quick,"Message")+" input="+Get(input,"CanStartActions")+" session="+Get(Get(context,"Runtime"),"SharedRuntime"));
                for(int frame=0;frame<130;frame++)
                {
                    NativeFrame(player);
                    if(frame==0)Require(player.selectedItem==17 && player.itemAnimation>0,"native override and first actual ItemCheck started mirror");
                    Sample(input,new[]{Keys.W});Call(shell,"ProcessInput");
                }
                Require(recalls==1,"native delayed recall branch exactly once, actual="+recalls);
                Require(player.selectedItem==2 && !(bool)Get(use,"Active") && !player.controlUseItem && !Main.mouseLeft,"held movement cannot strand selection or synthetic input");
                Require(before.Select((item,i)=>ReferenceEquals(item,player.inventory[i])).All(v=>v) && Main.mouseItem.IsAir && player.inventory[17].type==50,"no inventory movement, mouse replacement or type rollback");
                Sample(input,new[]{Keys.J});Call(shell,"ProcessInput");player.selectedItemState.Update();
                Require(player.selectedItem==17 && (bool)Get(use,"Active"),"interrupted fixture obtained native override");
                Sample(input,new[]{Keys.W});NativeFrame(player);
                Require(player.selectedItem==2 && !(bool)Get(use,"Active"),"skip first ItemCheck then native return must retire the old use lease");
                Sample(input,new[]{Keys.J});Call(shell,"ProcessInput");Main.drawingPlayerChat=true;
                try { NativeFrame(player);Require(player.selectedItem==2 && !(bool)Get(use,"Active"),"chat opening after dispatch cancels before transform/pulse"); }
                finally {Main.drawingPlayerChat=false;}
                NativeQuickUseMatrix.Run(context,entry);
                NativeQuickGestureChecks.Run(context,entry);
                NativeQuickManualInputChecks.Run(context,entry);
                NativeQuickNetworkChecks.Run(context,entry);
                NativeQuickLifecycleChecks.Run(context,entry);
                NativeQuickPersistenceChecks.Run(context,entry);
                Require((bool)Call(quick,"Delete",entry.Id),"production delete accepted");
                Until(()=>{Call(quick,"Poll");bindings.Poll();return !settings.Busy && !bindings.Busy && bindings.Get(entry.ActionId)==null;});
                var saved=HotkeyDocument.Decode(File.ReadAllBytes(Path.Combine(root,"JueMingRData","config","hotkeys.json")));
                Require(!saved.Entries.Any(row=>row.Key==entry.ActionId),"production domain deletion actually removes binding row");
                Console.WriteLine("PASS: production shared dispatch, real native temporary selection and delayed mirror ItemCheck branch, movement-held return; teleport outlet intercepted.");
                NativeFavoriteChecks.Run(context);
                NativeQuickUiChecks.Run(context);
                visual?.Invoke(context);
            }
            finally
            {
                Main.gameMenu=true;Call(context,"UpdateRuntime");
                // End the real session first so its last edits are included
                // before the isolated fixture releases the file workers.
                var favorites=assembly.GetType("JueMingR.TerrariaHost.ChestFavorites.FavoriteSlots")?.GetProperty("Owner",Flags)?.GetValue(null);
                if(favorites!=null)Call(favorites,"Exit",null,EventArgs.Empty);
                var quick=GetOptional(context,"QuickItems");if(quick!=null)Call(quick,"Exit",null,EventArgs.Empty);
                var coin=GetOptional(context,"CoinDeposit");if(coin!=null)Call(coin,"Exit",null,EventArgs.Empty);
                var recoveryHost=GetOptional(context,"Recovery");if(recoveryHost!=null){Call(recoveryHost,"Exit",null,EventArgs.Empty);assembly.GetType("JueMingR.TerrariaHost.Recovery.RecoveryHooks").GetMethod("Uninstall",Flags).Invoke(null,null);}
                var processingHost=GetOptional(context,"Processing");if(processingHost!=null){Call(processingHost,"Exit",null,EventArgs.Empty);assembly.GetType("JueMingR.TerrariaHost.Processing.ProcessingHooks").GetMethod("Uninstall",Flags).Invoke(null,null);assembly.GetType("JueMingR.TerrariaHost.Processing.ReforgeHooks").GetMethod("Uninstall",Flags).Invoke(null,null);}
                var toolsHost=GetOptional(context,"Tools");if(toolsHost!=null){Call(toolsHost,"Exit",null,EventArgs.Empty);assembly.GetType("JueMingR.TerrariaHost.Tools.ToolHooks").GetMethod("Uninstall",Flags).Invoke(null,null);}
                var onboarding=GetOptional(context,"onboarding");if(onboarding!=null)Call(onboarding,"Exit",null,EventArgs.Empty);
                var browser=GetOptional(context,"Browser");if(browser!=null)((IDisposable)browser).Dispose();StopContext(context);
                foreach(var method in isolation.GetPatchedMethods().ToArray())isolation.Unpatch(method,HarmonyPatchType.All,isolation.Id);
                foreach(var method in inputHooks.GetPatchedMethods().ToArray())inputHooks.Unpatch(method,HarmonyPatchType.All,inputHooks.Id);
                assembly.GetType("JueMingR.TerrariaHost.QuickItems.QuickItemHooks").GetMethod("Uninstall",Flags).Invoke(null,null);
                assembly.GetType("JueMingR.TerrariaHost.KeepFavorited.FavoriteHooks").GetMethod("Uninstall",Flags).Invoke(null,null);
                assembly.GetType("JueMingR.TerrariaHost.ChestFavorites.FavoriteChestLifecycle")?.GetMethod("Uninstall",Flags)?.Invoke(null,null);
            }
        }
        private static void Initialize()
        {
            NativeTestAudio.Install(typeof(Main).Assembly);
            NativeTestAudio.Report("native-fixture-initialization");
            LanguageManager.Instance.SetLanguage("en-US");Lang.InitializeLegacyLocalization();Main.rand=new UnifiedRandom(123);
            Main.gameMenu=Main.dedServ=Main.hideUI=Main.mapFullscreen=Main.inFancyUI=Main.onlyDrawFancyUI=Main.ingameOptionsWindow=false;
            Main.netMode=Main.myPlayer=0;Main.screenWidth=960;Main.screenHeight=640;
            Main.ToggleGameplayUpdates(true);Main.gamePaused=false;
            Main.maxTilesX=Main.maxTilesY=120;Main.tile=new Tile[120,120];for(int x=0;x<120;x++)for(int y=0;y<120;y++)Main.tile[x,y]=new Tile();
            Main.Map=new Terraria.Map.WorldMap(120,120);Main.player[0]=new Player{active=true,whoAmI=0,position=new Vector2(640,640),gravDir=1};Main.clientPlayer=new Player();
            Main.LocalPlayer.chest=-1;Main.LocalPlayer.sign=-1;Player.tileTargetX=Player.tileTargetY=40;
            for(int i=0;i<Main.projectile.Length;i++)Main.projectile[i]=new Projectile();for(int i=0;i<Main.dust.Length;i++)Main.dust[i]=new Dust();
            for(int i=0;i<Main.npc.Length;i++)Main.npc[i]=new NPC();
            for(int i=0;i<Main.combatText.Length;i++)Main.combatText[i]=new CombatText();
            for(int i=0;i<Main.item.Length;i++)Main.item[i]=new WorldItem();
            var profile=new PlayerInputProfile("G05 isolated defaults");profile.Initialize(PresetProfiles.Redigit);typeof(PlayerInput).GetField("_currentProfile",Flags).SetValue(null,profile);PlayerInput.Triggers.Initialize();
            ContentSamples.Initialize();ItemID.Sets.PostSetupContent();
            Main.dedServ=true;try{RuntimeHelpers.RunClassConstructor(typeof(Terraria.Graphics.Capture.CaptureManager).TypeHandle);}finally{Main.dedServ=false;}
            typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,Matrix.Identity);FiniteCostChecks.SetCpuFont(8);
            Terraria.GameContent.FontAssets.CombatText[0]=Terraria.GameContent.FontAssets.MouseText;
            Terraria.GameContent.FontAssets.CombatText[1]=Terraria.GameContent.FontAssets.MouseText;
            Main.GameViewMatrix=new Terraria.Graphics.SpriteViewMatrix(null);Main.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0,0,960,640));
            typeof(PlayerInput).GetField("_originalScreenWidth",Flags).SetValue(null,960);typeof(PlayerInput).GetField("_originalScreenHeight",Flags).SetValue(null,640);typeof(PlayerInput).GetField("RawMouseScale",Flags).SetValue(null,Vector2.One);
            Main.mouseItem=new Item();FocusHelper.IsSelectedApplication=true;
        }
        internal static void Sample(object input,Keys[] keys)
        {
            Main.keyState=new KeyboardState(keys);PlayerInput.MouseInfo=new MouseState(200,200,0,ButtonState.Released,ButtonState.Released,ButtonState.Released,ButtonState.Released,ButtonState.Released);
            PlayerInput.Triggers.Reset();PlayerInput.Triggers.Current.Up=keys.Contains(Keys.W);PlayerInput.Triggers.Update();Main.mouseLeft=false;
            Call(input,"BeginUpdate");Call(input,"AfterMapping");Call(input,"AfterKeyboardRefresh");
        }
        internal static void NativeFrame(Player player)
        {
            BeginWorldStep();
            typeof(Player).GetMethod("ResetControls",Flags).Invoke(player,null);PlayerInput.Triggers.Current.CopyInto(player);
            player.selectedItemState.Update();typeof(Player).GetMethod("TrySyncingInput",Flags).Invoke(player,null);player.ItemCheck();
        }
        // These fixtures execute selected native stages, not Main.DoUpdate.
        // Supply the world's entry counter exactly once per simulated step;
        // input sampling and empty outer callbacks deliberately do not do so.
        internal static void BeginWorldStep()
        {typeof(Main).GetField("_gameUpdateCount",Flags).SetValue(null,unchecked(Main.GameUpdateCount+1));}
        // These establish whether a business check can run at all. They must
        // remain fatal host faults, never the aggregatable Require assertions.
        private static void RequireHostIdentity(bool value,string reason){if(!value)throw new InvalidDataException("Native fixture identity: "+reason);}
        internal static void Until(Func<bool> done) {var until=DateTime.UtcNow.AddSeconds(8);while(!done()){if(DateTime.UtcNow>until)throw new Exception("G05 worker timeout");Thread.Sleep(2);}}
        private static void Patch(Harmony harmony,MethodInfo method,string prefix) {Require(method!=null,"native fixture exact outlet exists: "+prefix);harmony.Patch(method,new HarmonyMethod(typeof(NativeQuickItemChecks).GetMethod(prefix,Flags)));}
        private static void BeforePredictionCode(out long __state){__state=System.Diagnostics.Stopwatch.GetTimestamp();}
        private static void AfterPredictionCode(long __state){predictionCodeMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-__state)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
        private static bool Recall(PlayerSpawnContext __0) {Require(__0==PlayerSpawnContext.RecallFromItem,"only recall outlet intercepted");recalls++;return false;}
        private static bool DrawHitbox(ref Rectangle __result) {__result=new Rectangle(0,0,24,24);return false;}
        private static bool NoNetwork() {throw new InvalidOperationException("Isolated fixture attempted real network output.");}
        private static bool NoParticles(){return false;}
    }
}
