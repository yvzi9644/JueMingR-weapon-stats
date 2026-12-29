using System;
using System.IO;
using JueMingR.Features.Processing;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Items;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Processing
{
    internal sealed class HostProcessing : IRuntimeFeature, IRuntimeFailureCleanup
    {
        internal static readonly string[] Actions={"processing.bags","processing.extraction","processing.reforge"};
        internal static readonly string[] Names={"持续开袋","自动提炼","自动重铸"};
        internal static readonly string[] Help={"按住shift长按右键点击匣子快速打开","靠近提炼机尝试自动提炼","按住原版锤子连续重铸，松手或命中勾选的前缀就停。一直未命中可能花光钱币。"};
        internal readonly SingleFeatureRuntime Runtime;
        internal readonly HostItems Items;
        internal readonly HostInputState Input;
        internal readonly ProcessingSettings[] Settings=new ProcessingSettings[3];
        internal readonly ContinuousBags Bags;
        internal readonly AutomaticExtraction Extraction;
        internal readonly AutomaticReforge Reforge;
        internal Func<bool> CanInterface;
        internal Func<bool> CanAutomaticInterface;
        internal Func<bool> BankGuardsReady;
        internal Func<bool> YieldTools;
        internal Func<bool> HeldUsePermit;
        internal Func<Item,bool> ToolsYieldProtection;
        private Player identityPlayer;
        private object identityWorld,identitySocket;
        private int identityMode;
        internal bool Available {get;private set;}
        internal F5.F5FailureReport BusinessReport {get;set;}
        internal Exception SetupError {get;private set;}
        internal string Error {get;private set;}
        private bool feedback;
        internal Player Player {get{return Runtime.IsSessionActive?Items.World.Player:null;}}
        public bool Enabled {get{return Value(0) || Value(1) || Value(2);}}
        internal HostProcessing(string directory,SingleFeatureRuntime runtime,HostItems items,HostInputState input)
        {
            Runtime=runtime;Items=items;Input=input;
            var files=new[]{"continuous-bags.json","extraction.json","reforge.json"};
            for(int i=0;i<3;i++)
            {
                string path=Path.Combine(directory,"JueMingRData","config","features",files[i]);
                if(i==1 || i==2)
                {
                    var file=new AtomicFileDocument(path,65536,true,".schema1-original");
                    Settings[i] = new ProcessingSettings(file, i, file.RetainLoadedSource,
                        () => new AtomicFileDocument(path, 65536, true, ".schema1-original", requireClearTemporary: true),
                        storage => ((AtomicFileDocument)storage).RetainLoadedSource());
                }
                else Settings[i] = new ProcessingSettings(new AtomicFileDocument(path, 65536), i,
                    reopen: () => new AtomicFileDocument(path, 65536, false, true, true));
            }
            Bags=new ContinuousBags(this);
            Extraction=new AutomaticExtraction(this);
            Reforge=new AutomaticReforge(this);
            try{ProcessingHooks.Install(this);ReforgeHooks.Install(this);Available=items.Available;}
            catch(Exception e){SetupError=e;ProcessingHooks.Uninstall();ReforgeHooks.Uninstall();Report("连续加工暂不可用，原版操作不受影响。");}
            Items.ControlledBag=Bags.Controls;
            Items.ObservesProcessing=()=>Bags.Executing;
            Items.AllowsOwnedProcessing=(array,slot)=>Bags.Owns(array,slot) || Extraction.Owns(array,slot);
            Items.AllowsProcessingPayment=()=>Reforge.Executing;
            Items.World.ProcessingProtection=Bags.ProtectIntent;
            AppDomain.CurrentDomain.ProcessExit+=Exit;
        }
        internal bool Controls(int feature){var s=Settings[feature];return Available && Player!=null && s.Loaded && !s.Busy && !s.Protected;}
        internal bool Value(int feature){return Available && Settings[feature].Ready && Settings[feature].Value.Enabled;}
        internal void Set(int feature,bool value){if(Controls(feature))Settings[feature].Set(feature==2?Reforge.Targets.WithEnabled(value):new ProcessingOptions(value,materials:Settings[feature].Value.Materials));}
        internal void Poll(){foreach(var s in Settings)s.Poll();}
        internal void Register(JueMingR.Platform.Hotkeys.HotkeyRegistry registry, Hotkeys.HotkeyStateFeedback feedback = null)
        {
            for(int i=0;i<3;i++)
            {
                int feature=i;var settings=Settings[feature];Action command=()=>Set(feature,!settings.Value.Enabled);
                if(feedback!=null)command=feedback.Committed(Actions[i],Names[i],command,()=>Value(feature)?1:0,()=>Controls(feature),
                    ()=>settings.AcceptedCommandId,()=>settings.CompletedCommandId,()=>settings.CompletionSucceeded);
                registry.Register(new JueMingR.Platform.Hotkeys.HotkeyAction(Actions[i],Names[i],JueMingR.Platform.Hotkeys.HotkeyContext.Gameplay,()=>Controls(feature),command));
            }
        }
        internal bool Admit(Player p)
        {return SafeContext(p) && Input.CanStartActions && !Main.gamePaused && (CanInterface?.Invoke()??false);}
        internal bool AdmitAutomatic(Player p)
        {return SafeContext(p) && Input.CanRunAutomaticActions && (CanAutomaticInterface?.Invoke()??false);}
        // Retention observes real context invalidation even when native input
        // did not run. It grants neither a new gesture nor a world action.
        internal bool Retain(Player p)
        {return SafeContext(p) && Input.CanRetainIntent && (CanInterface?.Invoke()??false);}
        internal bool RetainAutomatic(Player p)
        {return SafeContext(p) && Input.CanRetainAutomaticIntent && (CanAutomaticInterface?.Invoke()??false);}
        private bool SafeContext(Player p)
        {
            return Available && p!=null && ReferenceEquals(p,Player) &&
                !p.dead && !p.CCed && !p.cursed && !p.noItems && !p.isOperatingAnotherEntity && !p.HasLockedInventory() &&
                !Items.World.Busy && !Main.mapFullscreen && !Main.inFancyUI && !Main.onlyDrawFancyUI && !Main.ingameOptionsWindow &&
                !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !PlayerInput.WritingText &&
                Main.CurrentInputTextTakerOverride==null && !Main.ServerSideCharacter && (Main.ActivePlayerFileData==null || !Main.ActivePlayerFileData.ServerSideCharacter) &&
                !WorldGen.isGeneratingOrLoadingWorld && !PlayerInput.UsingGamepadUI;
        }
        public void OnSessionStarted()
        {
            object socket=Main.netMode==1?Netplay.Connection.Socket:null;
            bool fresh=!ReferenceEquals(identityPlayer,Main.LocalPlayer) || Main.ActiveWorldFileData!=null && !ReferenceEquals(identityWorld,Main.ActiveWorldFileData) ||
                socket!=null && !ReferenceEquals(identitySocket,socket) || identityMode!=Main.netMode;
            identityPlayer=Main.LocalPlayer;if(Main.ActiveWorldFileData!=null)identityWorld=Main.ActiveWorldFileData;if(socket!=null || Main.netMode==0)identitySocket=socket;identityMode=Main.netMode;
            if(fresh && Available){Error=null;feedback=false;}
            Bags.StartSession(fresh);
            Extraction.Reset(fresh);
            Reforge.Reset(fresh);
        }
        public void OnSessionEnded(){if(Main.gameMenu)identityPlayer=null;Bags.EndSession();Extraction.Reset(false);Reforge.Reset(false);}
        public void Update(ulong tick){Items.World.RefreshManualRelease();Extraction.Update();Reforge.Update();if(Value(0))Bags.Update();else Bags.ReleaseIntent();}
        public void FailClosed(){Available=false;Bags.ReleaseIntent();Extraction.Cancel();Report("连续加工已停止；结果未确认的操作不会重试。");}
        public void UpdateFailureCleanup(ulong tick)
        {
            // Return an active selection without starting new work.
            Items.World.RefreshManualRelease();Extraction.Update();
        }
        internal void Report(string message){if(Error==message)return;Error=message;feedback=true;}
        internal void TakeFeedback(Action<string> display){foreach(var s in Settings)s.TakeFeedback(display);if(feedback){feedback=false;display(Error);}}
        internal void Exit(object sender,EventArgs e){AppDomain.CurrentDomain.ProcessExit-=Exit;Reforge.Targets.Detach();foreach(var s in Settings)s.Stop(750);}
    }
}
