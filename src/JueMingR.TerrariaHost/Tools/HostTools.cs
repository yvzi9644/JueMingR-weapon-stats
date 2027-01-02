using System;
using System.IO;
using JueMingR.Features.Tools;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Runtime;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Items;
using JueMingR.TerrariaHost.Npcs;
using Terraria;
using Terraria.GameInput;
#if JMR_BLUEPRINT_DIAGNOSTIC
using JueMingR.TerrariaHost.Blueprint;
#endif

namespace JueMingR.TerrariaHost.Tools
{
    internal sealed class HostTools : IRuntimeFeature, IRuntimeFailureCleanup
    {
        internal static readonly string[] Actions={"tools.capture","tools.herbs","tools.mining"};
        internal const string SelectAction="tools.mining.select";
        internal static readonly string[] Names={"自动捕捉","自动收获","自动挖矿"};
        internal readonly ToolSettings[] Settings=new ToolSettings[3];
        internal readonly SingleFeatureRuntime Runtime;
        internal readonly HostItems Items;
        internal readonly HostInputState Input;
        internal readonly NativeNpcObservation Npcs;
        internal readonly ToolUse Use;
        internal Combat.HostCombat Combat;
        internal AfkMode.HostAfkMode Afk;
        internal Movement.SmartFallHost FallRescue;
        internal readonly AutoCapture Capture;
        internal readonly HerbHarvest Herbs;
        internal readonly AutoMining Mining;
        internal readonly FishingBorrow Fishing;
        private readonly Func<Item,bool> priorProtection;
        internal Func<bool> CanInterface;
        internal Func<bool> CanCaptureInterface;
        internal Func<bool> CanInventoryPreparationInterface;
        internal Func<bool> CanMouseInterface;
        internal Func<bool> CanFishingInterface;
        internal Func<bool> OtherUseReady;
        internal bool ManualLeft {get{return PlayerInput.Triggers.Current.MouseLeft && !(Combat?.Handoff.AllowsTools??false);}}
        internal bool ManualRight {get{return PlayerInput.Triggers.Current.MouseRight && !(Combat?.Handoff.AllowsTools??false);}}
        internal Func<bool> FishingEnabled;
        internal Func<Player,ToolIntent> FishingChoice;
        internal Action<Player,Item> FishingStarted;
        internal Action<Player,Projectile> FishingProjectile;
        internal Action FishingManualSelection;
        internal Func<bool> BuildEnabled;
        internal Func<Player,ToolIntent> BuildChoice;
        internal Func<bool> BuildReady;
        internal Action<Player,Projectile> BuildProjectile;
        internal Action<Player> BuildNeutralLookup;
        internal Func<Item[],int,bool> BuildPreparationOwns;
        internal Func<Item,bool> BuildCleanupMaterial;
        internal Func<Player,bool> BuildPreparationRetainsIntent;
        internal Func<Item,bool> BuildPendingMaterial;
        internal Feedback.LocalShortFeedback Feedback;
        private bool report;
        private int roundRobin;
        // Failed native calls retire their use token normally. Only the
        // affected physical tool or preparation material must not be retried.
        internal readonly ItemRetryGuard InterruptedTools = new ItemRetryGuard();
        internal readonly ItemRetryGuard InterruptedPreparation = new ItemRetryGuard();
        private Player identityPlayer;
        private object identityWorld,identitySocket;
        private int identityMode;
        internal long SelectionIntent {get;private set;}
        internal long ManualSelectionFrame=-1,NextUseFrame;
        private uint nativeTick;
        private ulong simulationTick;
        // .8 advances GameUpdateCount on entry to DoUpdateInWorld_Inner,
        // before players/projectiles. Outer Update and even HandleInput may
        // skip that stage. This measures simulation opportunities, not success
        // or server acknowledgement; it never authorizes another operation.
        internal ulong Tick
        {
            get
            {
                uint current=Main.GameUpdateCount;
                // Natural uint wrap is a small step. A native rollback retires
                // finite waits via a large age, without renewing unknown work.
                simulationTick+=unchecked(current-nativeTick);nativeTick=current;
                return simulationTick;
            }
        }
        internal bool Available {get;private set;}
        // Only for dependent constructors during this synchronous composition.
        // They must bind in declaration order and confirm Available at commit.
        internal bool CanInstallDependentHooks => Items.Available &&
            (Available || (StartupHooks.IsCollecting && SetupError == null));
        internal Exception SetupError {get;private set;}
        internal string Error {get;private set;}
        internal Player Player {get{return Runtime.IsSessionActive?Items.World.Player:null;}}
        public bool Enabled {get{return Mode(0)!=0 || Mode(1)!=0 || Mode(2)!=0 || Use.Active || Fishing.Active || (FishingEnabled?.Invoke()??false) || (BuildEnabled?.Invoke()??false);}}
        internal HostTools(string directory,SingleFeatureRuntime runtime,HostItems items,HostInputState input,NativeNpcObservation npcs)
        {
            Runtime=runtime;Items=items;Input=input;Npcs=npcs;
            string[] files={"auto-capture.json","herb-harvest.json","auto-mining.json"};
            for (int i = 0; i < 3; i++)
            {
                string path = Path.Combine(directory,"JueMingRData","config","features",files[i]);
                Settings[i] = new ToolSettings(new AtomicFileDocument(path, 65536), i,
                    () => new AtomicFileDocument(path, 65536, false, true, true));
            }
            Use=new ToolUse(this);Capture=new AutoCapture(this);Herbs=new HerbHarvest(this);Mining=new AutoMining(this);Fishing=new FishingBorrow(this);
            items.World.Track(InterruptedTools);
            items.World.Track(InterruptedPreparation);
            priorProtection=items.World.AdditionalProtection;
            items.World.AdditionalProtection=item=>(priorProtection?.Invoke(item)??false) || Use.ProtectOriginal(item) || Fishing.ProtectRod(item) || Herbs.ProtectSeed(item);
            items.AllowsOwnedTools=Use.Owns;
            items.OwnsBuildHeldMaterial=Use.OwnsBuildMaterial;
            StartupHooks.Install(() => ToolHooks.Install(this),
                e => { SetupError=e; ToolHooks.Uninstall(); Report("自动采集暂不可用，原版操作不受影响。"); },
                () => Available=items.Available);
            AppDomain.CurrentDomain.ProcessExit+=Exit;
        }
        internal int Mode(int i){return Available && Settings[i].Ready?Settings[i].Value.Mode:0;}
        // Pending persistence revokes execution, not a retained enabled
        // region. Explicit off or a failed/unknown save does retire intent.
        internal bool KeepsIntent(int i){var s=Settings[i];return Available && s.Loaded && !s.Protected && s.Message==null && s.Value.Mode!=0 && (!s.Busy || s.RequestedMode!=0);}
        internal bool Controls(int i){return Available && Player!=null && Settings[i].Loaded && !Settings[i].Busy && !Settings[i].Protected;}
        internal void Set(int i,int mode){if(Controls(i))Settings[i].Set(Settings[i].Value.WithMode(mode));}
        internal static string ModeName(int feature,int mode){return mode==0?"关闭":feature==0?(mode==1?"自动":"手持"):feature==2?(mode==1?"快捷键":"自动"):"开启";}
        internal void Poll()
        {
            foreach(var s in Settings)s.Poll();Input.UseGesture.ToolsEnabled=Available && Mode(2)!=0;
            if(Use.Active && ModeFor(Use.Intent.Kind)==0)Use.Cancel();
            if(Mode(0)!=1)Fishing.Cancel();if(!KeepsIntent(1))Herbs.Reset();if(!KeepsIntent(2))Mining.Clear();
        }
        private int ModeFor(ToolKind kind)
        {
            if(kind==ToolKind.Build)return (BuildEnabled?.Invoke()??false)?1:0;
            if(kind==ToolKind.FishingPull || kind==ToolKind.FishingCast || kind==ToolKind.FishingCut || kind==ToolKind.FishingChum)return (FishingEnabled?.Invoke()??false)?1:0;
            return Mode(kind==ToolKind.Capture || kind==ToolKind.Recast?0:kind==ToolKind.Harvest || kind==ToolKind.Seed?1:2);
        }
        internal void Register(HotkeyRegistry registry,Hotkeys.HotkeyStateFeedback feedback)
        {
            for(int i=0;i<3;i++)
            {
                int domain=i;var s=Settings[i];Action command=()=>{if(Controls(domain))s.Set(s.Value.Toggle());};
                if(feedback!=null)command=feedback.Committed(Actions[i],Names[i],command,()=>Mode(domain),()=>Controls(domain),()=>s.AcceptedCommandId,()=>s.CompletedCommandId,()=>s.CompletionSucceeded,m=>ModeName(domain,m));
                registry.Register(new HotkeyAction(Actions[i],Names[i],HotkeyContext.Gameplay,()=>Controls(domain),command));
            }
            registry.Register(new HotkeyAction(SelectAction,"选择挖矿区域",HotkeyContext.Gameplay,()=>Controls(2) && Mode(2)!=0,Select));
        }
        private void Select(HotkeyChord chord)
        {
            // Selection only records a region during HandleInput, before the
            // world step. Its later swings still require automatic admission.
            Input.ClaimUseGesture(chord);var p=Player;if(!Input.CanStartActions || !CanRetainUse(p,false))return;
            bool ok=false;
            string message;
            if(!AutoMining.HasPick(p))message="请先手持镐或钻头";
            else
            {
                var point=Main.MouseWorld;int x=(int)(point.X/16),y=(int)(point.Y/16);
                var tile=World.WorldTileObservation.ReadCurrent(x,y);
                if(!tile.Readable)message="暂时无法识别目标方块";
                else if(!tile.Active)message="请将光标对准矿物";
                else if(!MiningRegion.Supported(tile.Type))message="该方块不支持自动挖矿";
                // Selection rechecks the seed before publishing the candidate.
                // Losing it here is different from observing air initially.
                else if(!Mining.Select(p,x,y,tile.Type,false))message="暂时无法识别目标方块";
                else
                {
                    ok=true;
                    message="已选中 "+Mining.Region.Count+(Mining.Region.Truncated?" 格，超出部分未加入":" 格挖矿区域");
                }
            }
            if(!ok && Mining.HasLiveRegion(p))message+="，保留原区域";
            Feedback?.Show(SelectAction,message,ok,()=>Runtime.IsSessionActive,Feedback.Capture());
        }
        internal bool Admit(Player p,bool heldInventory)
        {return
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Gate(Input.CanRunAutomaticActions,BuildTraceReason.InputGate) &&
#else
            Input.CanRunAutomaticActions &&
#endif
            CanRetainUse(p,heldInventory);}
        // Retention never authorizes a consumer. An outer update without a
        // native input sample must not tear down a still safe continuous use.
        internal bool CanRetainUse(Player p,bool heldInventory)
        {return CanInterface!=null &&
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Gate(CanInterface(),BuildTraceReason.InterfaceGate) && BlueprintBuildTrace.Gate(CanRetainPlayer(p,heldInventory),BuildTraceReason.ToolsGate);
#else
            CanInterface() && CanRetainPlayer(p,heldInventory);
#endif
        }
        // Inventory/cursor are exempt only for the builder's exact native
        // preparation owner. This is a preference-retention query, never an
        // automatic action or input-retention permit.
        internal bool CanRetainBuildPreparationIntent(Player p)
        { return BuildPreparationRetainsIntent?.Invoke(p) == true && CanInterface?.Invoke() == true && CanRetainPlayer(p, false, true); }
        // Equipment shares the same ownership proof as other autonomous work.
        internal bool AdmitFishingEquipment(Player p,bool interfaceAllowed)
        {return Input.CanRunAutomaticActions && interfaceAllowed && CanRetainPlayer(p,true);}
        // Existing fishing owners retain selection through focus quarantine
        // and network locks; Admit still requires a real usable world step.
        internal bool CanRetainFishingUse(Player p,bool heldInventory)
        {return CanRetainBackgroundUse(p,heldInventory);}
        // Focus asks before the current pause decision. Retention alone
        // cannot authorize use through a pause or an inventory lock.
        internal bool CanRetainBackgroundUse(Player p,bool heldInventory)
        {return CanInterface?.Invoke()==true && CanRetainPlayer(p,heldInventory,false,true);}
        internal Func<bool> FishingBackgroundDemand;
        // Only capture and the return owed by its own rod loan share this
        // permission. Ordinary fishing and held tools retain their old gates.
        internal bool RetainCapture(Player p,bool loan)
        {
            return (CanCaptureInterface ?? CanInterface)?.Invoke()==true &&
                !Input.ManualItemInput(false,Combat?.Handoff.AllowsTools==true) &&
                !ManualLeft && !PlayerInput.Triggers.Current.Throw && CanRetainPlayer(p,false,false,loan,true);
        }
        internal bool AdmitCapture(Player p) => Input.CanRunAutomaticActions && RetainCapture(p,false);
        private bool CanRetainPlayer(Player p,bool heldInventory,bool buildPreparationIntent=false,bool ownedFishing=false,bool capture=false)
        {
            // Draw-owned mouseInterface can be stale while the window is not
            // drawn. Actual menus, text, manual items and operation owners below
            // remain authoritative; background admission never clears them.
            // Only the exact preparation owner (checked by the sole caller)
            // can retain preference across its pause/closure tail. The public
            // input permission and all automatic action gates stay unchanged.
            return Available && p!=null && ReferenceEquals(p,Player) &&
                (ownedFishing || Input.CanRetainAutomaticIntent || buildPreparationIntent && !Input.IsFocused && Main.CanUpdateGameplay) &&
                (!Main.gamePaused || buildPreparationIntent || ownedFishing) && !p.dead && !p.CCed && !p.cursed && !p.noItems && !p.isOperatingAnotherEntity && (ownedFishing || !p.HasLockedInventory()) &&
                !Items.World.Busy && !Items.World.HasManualOperation && !Main.mapFullscreen && !Main.inFancyUI && !Main.onlyDrawFancyUI && !Main.ingameOptionsWindow &&
                !Main.blockInput && !Main.drawingPlayerChat && !Main.editSign && !Main.editChest && !PlayerInput.WritingText && Main.CurrentInputTextTakerOverride==null &&
                !Main.ServerSideCharacter && (Main.ActivePlayerFileData==null || !Main.ActivePlayerFileData.ServerSideCharacter) && !WorldGen.isGeneratingOrLoadingWorld &&
                !PlayerInput.UsingGamepadUI && p.chest==-1 && p.talkNPC<0 && p.sign<0 && Main.npcShop==0 &&
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Gate(capture || (CanMouseInterface?.Invoke()??(!Input.IsFocused || !p.mouseInterface)),BuildTraceReason.MouseGate) &&
#else
                (capture || (CanMouseInterface?.Invoke()??(!Input.IsFocused || !p.mouseInterface))) &&
#endif
                Main.mouseItem!=null && (buildPreparationIntent || Main.mouseItem.IsAir) &&
                (!Main.playerInventory || capture || buildPreparationIntent || heldInventory && p.selectedItem>=0 && p.selectedItem<10) && !ManualRight && !PlayerInput.Triggers.Current.SmartSelect;
        }
        internal bool Candidate(Player p,int i,bool seed=false)
        {return i>=0 && i<50 && p.inventory[i]!=null && !p.inventory[i].IsAir && !InterruptedTools.Contains(p.inventory[i]) && !Items.Ownership.IsProtected(i) && !p.inventoryChestStack[i] && !Items.World.ManualMaterials.Contains(p.inventory[i]) && !(priorProtection?.Invoke(p.inventory[i])??false) && (seed || !Herbs.ProtectSeed(p.inventory[i]));}
        internal bool ProtectedAfterYield(Item item){return (priorProtection?.Invoke(item)??false) || Fishing.ProtectRod(item) || Herbs.ProtectSeed(item);}
        // Materials and construction consume this same qualification. A live
        // building lease may still observe its own exact source; another use
        // token, manual transfer or pending item transaction remains protected.
        internal bool BuildInventoryEligible(int slot,Item item)
        {
            var p=Player;
            return p!=null && slot>=0 && slot<50 && item!=null && ReferenceEquals(p.inventory[slot],item) && !item.IsAir &&
                (!Items.Ownership.IsProtected(slot) || Use.OwnsBuildSource(p.inventory,slot) || (BuildPreparationOwns?.Invoke(p.inventory,slot)??false)) &&
                !InterruptedPreparation.Contains(item) && !(BuildCleanupMaterial?.Invoke(item)??false) && !(BuildPendingMaterial?.Invoke(item)??false) && !p.inventoryChestStack[slot] &&
                !Items.World.ManualMaterials.Contains(item) && !(priorProtection?.Invoke(item)??false) && !Herbs.ProtectSeed(item) && !Fishing.ProtectRod(item);
        }
        internal ToolIntent Choose(Player p)
        {
#if JMR_BLUEPRINT_DIAGNOSTIC
            BlueprintBuildTrace.Hit(BuildTraceStage.ToolsChoose);
#endif
            if(!Enabled || Use.Active || (FallRescue?.CobwebOpportunityReserved(p)??false) || ManualLeft || p.selectedItemState.HasBufferedChange)
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Count(BuildTraceReason.ToolsOccupied);
#endif
                return null;
            }
            var restore=Fishing.Choose(p);if(restore!=null)
            {
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Count(BuildTraceReason.OtherTool);
#endif
                return restore;
            }
            for(int i=0;i<5;i++)
            {
                int domain=(roundRobin+i)%5;ToolIntent result=domain==0?Capture.Choose(p):domain==1?Herbs.Choose(p):domain==2?Mining.Choose(p):domain==3?FishingChoice?.Invoke(p):BuildChoice?.Invoke(p);
                if(result==null)continue;roundRobin=(domain+1)%5;
#if JMR_BLUEPRINT_DIAGNOSTIC
                BlueprintBuildTrace.Count(result.Kind==ToolKind.Build?BuildTraceReason.BuildChosen:BuildTraceReason.OtherTool);
#endif
                return result;
            }
            return null;
        }
        internal bool Ready(){var p=Player;return p!=null && !Use.Active && (Capture.Ready(p) || Herbs.Ready(p) || Mining.Ready(p) || (BuildReady?.Invoke()??false));}
        internal bool Contended(ToolKind kind,out bool external)
        {
            external=false;var p=Player;if(p==null)return false;
            external=OtherUseReady?.Invoke()??false;
            bool other=kind!=ToolKind.Capture && Capture.Ready(p) || kind!=ToolKind.Harvest && Herbs.Ready(p) || kind==ToolKind.Harvest && Herbs.SeedReady(p) || kind!=ToolKind.Mining && Mining.Ready(p) || kind!=ToolKind.Build && (BuildReady?.Invoke()??false);
            return external || other;
        }
        internal void ManualSelection(){SelectionIntent++;ManualSelectionFrame=Input.Frame;Combat?.WhipSwitch.ManualSelection();Combat?.Use.ManualSelection();Combat?.Handoff.Reset();Fishing.Cancel();Use.HandToManual();FishingManualSelection?.Invoke();}
        internal void Yield(){Use.Cancel();if(Player!=null && Player.selectedItemState.CanChangeSelectedItemImmediately)Use.Retire();NextUseFrame=Input.Frame+1;}
        public void OnSessionStarted()
        {
            object socket=Main.netMode==1?Netplay.Connection.Socket:null;
            bool fresh=!ReferenceEquals(identityPlayer,Main.LocalPlayer) || !ReferenceEquals(identityWorld,Main.ActiveWorldFileData) || !ReferenceEquals(identitySocket,socket) || identityMode!=Main.netMode;
            identityPlayer=Main.LocalPlayer;identityWorld=Main.ActiveWorldFileData;identitySocket=socket;identityMode=Main.netMode;
            Use.Retire();if(fresh){InterruptedTools.Clear();InterruptedPreparation.Clear();Capture.ClearUnknown();Herbs.ClearUnknown();Error=null;report=false;}Capture.Reset();Herbs.Reset();Mining.Clear();Fishing.Reset();SelectionIntent++;NextUseFrame=Input.Frame+1;
            nativeTick=Main.GameUpdateCount;simulationTick=0;
        }
        public void OnSessionEnded(){Use.Retire();Capture.Reset();Herbs.Reset();Mining.Clear();Fishing.Reset();SelectionIntent++;}
        internal bool MatchesRetainedSession(Player p)
        {
            // Native return/decoder callbacks may precede the next outer
            // identity observation. A retained generation alone cannot lend
            // an old duty to a replaced player, world or connection socket.
            return Runtime.HasRetainedSession && !Main.gameMenu && !Main.dedServ && (Main.netMode==0 || Main.netMode==1) &&
                Main.player!=null && Main.myPlayer>=0 && Main.myPlayer<Main.player.Length && p!=null && p.active &&
                ReferenceEquals(p,Main.player[Main.myPlayer]) && ReferenceEquals(p,identityPlayer) &&
                ReferenceEquals(identityWorld,Main.ActiveWorldFileData) && identityMode==Main.netMode &&
                (Main.netMode!=1 || Netplay.Connection!=null) &&
                ReferenceEquals(identitySocket,Main.netMode==1?Netplay.Connection.Socket:null);
        }
        public void Update(ulong tick)
        {
            Use.Update();Fishing.Update();Herbs.Update();Mining.Update();
        }
        public void FailClosed(){Available=false;Use.Cancel();Fishing.Cancel();Herbs.Reset();Mining.Clear();Report("自动采集已停止，未确认的操作不会重试。");}
        public void UpdateFailureCleanup(ulong tick)
        {
            // The shared Runtime retains this session identity only for the
            // existing selection/ItemCheck lease. No chooser or tool planner runs.
            Use.UpdateFailureCleanup();
        }
        internal void Report(string message){if(Error==message)return;Error=message;report=true;}
        internal void TakeFeedback(Action<string> display){foreach(var s in Settings)s.TakeFeedback(display);if(report){report=false;display(Error);}}
        private void Exit(object sender,EventArgs e){AppDomain.CurrentDomain.ProcessExit-=Exit;foreach(var s in Settings)s.Stop(750);}
    }
}
