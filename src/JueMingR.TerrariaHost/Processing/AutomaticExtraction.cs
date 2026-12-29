using System;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Processing
{
    // Native SelectedItemState owns selection and animation. This owner holds
    // one exact material through that animation; each consume is revalidated.
    internal sealed class AutomaticExtraction
    {
        private readonly HostProcessing host;
        private Player player;
        private Item material;
        private int slot,original,type,expected,dropReturns;
        private long token,session,frame,nextProbe;
        private bool cancelled,inCheck,borrowed,attempted,yieldingTools;
        private ExtractionMachine machine;
        private bool machineCached;
        private Vector2 machinePosition;
        private int machineReach;
        private object machineTiles;
        private int mouseX,mouseY,targetX,targetY,ownMouseX,ownMouseY,ownTargetX,ownTargetY;
        private bool mouseLeft;
        private readonly ItemRetryGuard interrupted=new ItemRetryGuard();
        internal Exception Failure {get;private set;}
        internal bool Active {get{return player!=null;}}
        internal long Operation {get{return token;}}
        internal AutomaticExtraction(HostProcessing host){this.host=host;host.Items.World.Track(interrupted);}
        private bool Admitted(Player p,bool retain=false)
        {
            return host.Value(1) && host.Settings[1].Value.Materials!=0 && (retain?host.RetainAutomatic(p):host.AdmitAutomatic(p)) && p.chest==-1 && p.talkNPC<0 && p.sign<0 && Main.npcShop==0 &&
                Main.mouseItem!=null && Main.mouseItem.IsAir && !p.selectedItemState.HasBufferedChange &&
                !PlayerInput.Triggers.Current.SmartSelect && ((host.HeldUsePermit?.Invoke()??false) ||
                !PlayerInput.Triggers.Current.MouseLeft && !PlayerInput.Triggers.Current.MouseRight &&
                (!host.Input.IsFocused || PlayerInput.MouseInfo.LeftButton==ButtonState.Released && PlayerInput.MouseInfo.RightButton==ButtonState.Released)) && !host.Items.World.HasManualOperation;
        }
        private bool Eligible(Item item){return item!=null && item.stack>0 && item.type>0 && item.type<ItemID.Sets.ExtractinatorMode.Length && ItemID.Sets.ExtractinatorMode[item.type]>=0 && host.Settings[1].Value.AllowsExtraction(item.type);}
        private bool Candidate(Player p,int i,bool afterYield=false){return i>=0 && i<50 && Eligible(p.inventory[i]) && !interrupted.Contains(p.inventory[i]) && !host.Items.Ownership.IsProtected(i) &&
            !p.inventoryChestStack[i] && !host.Items.World.ManualMaterials.Contains(p.inventory[i]) && !((afterYield?host.ToolsYieldProtection??host.Items.World.AdditionalProtection:host.Items.World.AdditionalProtection)?.Invoke(p.inventory[i])??false);}
        internal bool Ready()
        {
            var p=host.Player;if(Active || p==null || !Admitted(p) || host.Input.Frame<nextProbe)return false;
            // Readiness asks whether returning the tool lease would allow
            // progress. Pick still rechecks every current protection before use.
            int slot=Candidate(p,p.selectedItem,true)?p.selectedItem:-1;
            for(int i=0;i<50 && slot<0;i++)if(Candidate(p,i,true))slot=i;
            return slot>=0 && TryMachine(p,p.inventory[slot]);
        }
        internal void Pick(Player p,ref int chosen,ref bool result)
        {
            if(!ReferenceEquals(p,host.Player))return;
            if(Active)
            {
                bool newer=p.selectedItem!=original;
                Retire(false);
                if(newer)return;
            }
            // A real competing candidate gets this next legal selection turn.
            // A fixed delay may expire while the old animation is still busy.
            if(yieldingTools){yieldingTools=false;return;}
            if(result || !Admitted(p) || host.Input.Frame<nextProbe)return;
            host.Items.World.RefreshManualRelease();
            int candidate=Candidate(p,p.selectedItem)?p.selectedItem:-1;
            for(int i=0;i<50 && candidate<0;i++)if(Candidate(p,i))candidate=i;
            if(candidate<0){nextProbe=host.Input.Frame+6;return;}
            if(!TryMachine(p,p.inventory[candidate])){nextProbe=host.Input.Frame+6;return;}
            long next=host.Items.Ownership.NewUseToken();if(!host.Items.Ownership.TryBeginUse(host.Runtime.Generation,candidate,next))return;
            token=next;session=host.Runtime.Generation;player=p;slot=candidate;original=p.selectedItem;material=p.inventory[slot];type=material.type;expected=material.stack;
            cancelled=false;chosen=slot;result=true;
        }
        private bool TryMachine(Player p,Item source)
        {
            // Cache only discovery, never consumption authority. The retained
            // full object is revalidated at each use; movement/reach/object
            // changes perform a fresh nearest selection in the bounded region.
            int reach=source.tileBoost+p.blockRange;
            if(machineCached && machinePosition==p.position && machineReach==reach && ReferenceEquals(machineTiles,Main.tile) && ExtractionMachine.Valid(p,source,machine.X,machine.Y))return true;
            machineCached=ExtractionMachine.Find(p,source,out machine);
            machinePosition=p.position;machineReach=reach;machineTiles=Main.tile;return machineCached;
        }
        // A config edit can commit between selection and a later native use.
        // Recheck the material before each use even if no busy frame was seen.
        private bool SameSource(){return player!=null && session==host.Runtime.Generation && ReferenceEquals(player.inventory[slot],material) && material.type==type && material.stack==expected && Eligible(material);}
        internal void BeforeSync(Player p)
        {
            if(!ReferenceEquals(p,player))return;
            if(cancelled || !Admitted(p) || p.selectedItem!=slot || !SameSource()){Cancel();return;}
            // This precedes native packet 13. No private network protocol or
            // synthetic physical mouse sample is introduced.
            p.controlUseItem=true;p.releaseUseItem=true;frame=host.Input.Frame;
        }
        internal bool Begin(Player p)
        {
            if(!ReferenceEquals(p,player) || p.selectedItem!=slot)return false;
            inCheck=true;dropReturns=0;attempted=false;
            if(cancelled || !Admitted(p) || !SameSource()){Cancel();return true;}
            mouseX=Main.mouseX;mouseY=Main.mouseY;mouseLeft=Main.mouseLeft;targetX=Player.tileTargetX;targetY=Player.tileTargetY;
            Aim();borrowed=true;return true;
        }
        private void Aim()
        {
            // Native drops read MouseScreen, whereas machine qualification
            // reads tileTarget. Both must describe the newly chosen part.
            Vector2 screen=Main.ReverseGravitySupport(new Vector2(machine.X*16+8,machine.Y*16+8)-Main.screenPosition);
            Main.mouseX=ownMouseX=(int)screen.X;Main.mouseY=ownMouseY=(int)screen.Y;Main.mouseLeft=true;
            Player.tileTargetX=ownTargetX=machine.X;Player.tileTargetY=ownTargetY=machine.Y;
        }
        internal bool Owns(Item[] array,int index){return inCheck && ReferenceEquals(array,player?.inventory) && index==slot && ReferenceEquals(array[index],material);}
        internal bool Place(Player p,ref Player.ItemCheckContext context)
        {
            if(!inCheck || !ReferenceEquals(p,player))return true;
            // Always intercept the whole placement branch in our own scope.
            // An invalid machine must not turn silt into a placed block.
            if(cancelled || !SameSource() || !Admitted(p))
            {context.SkipItemConsumption=true;Cancel();return false;}
            if(p.ItemTimeIsZero && p.itemAnimation>0 && p.controlUseItem)
            {
                if(!TryMachine(p,material)){context.SkipItemConsumption=true;Cancel();return false;}
                Aim();
                attempted=true;ProcessingHooks.Extract(p,ref context);
            }
            else context.SkipItemConsumption=true;
            return false;
        }
        // A returned drop call proves native generation/request was attempted,
        // never server acknowledgement, a usable world slot, or a later pickup.
        internal void Product(Player p){if(inCheck && ReferenceEquals(p,player))dropReturns++;}
        internal void End(Player p,long operation,bool entered,Exception error)
        {
            if(!entered || operation!=token || !ReferenceEquals(p,player))return;
            RestoreMouse();inCheck=false;
            if(error!=null)
            {
                Failure=error;Fail();
                host.BusinessReport?.Report("processing","extract",error,
                    dropReturns==0?"product-unconfirmed":material.stack==expected-1?"drop-and-debit":"drop-debit-unconfirmed");
                return;
            }
            int after=material.stack;
            if(dropReturns>0)
            {
                if(!ReferenceEquals(p.inventory[slot],material) && !p.inventory[slot].IsAir || after!=expected-1){Fail();return;}
                expected=after;if(after<=0 || material.IsAir)Cancel();
                if(host.YieldTools?.Invoke()??false){yieldingTools=true;Cancel();}
            }
            // Native cleanup may turn a proved last consumption into Air on a
            // later animation frame. That frame did not start another extract.
            else if(attempted && (material.type!=type || after!=expected)){Fail();return;}
        }
        private void Fail()
        {
            // Keep the native animation lease only until selection returns.
            // No subsequent automatic selection may replay this material.
            interrupted.Hold(material);Cancel();
            host.Report("提炼结果未确认，已跳过这堆材料。其他材料仍可自动提炼。");
        }
        internal void Cancel()
        {
            cancelled=true;
            if(player!=null && player.selectedItemState.HasActiveOverride && !player.selectedItemState.HasBufferedChange)host.Items.ReturnSelection(()=>player.selectedItemState.Select(original));
            if(player!=null && frame==host.Input.Frame && (!PlayerInput.Triggers.Current.MouseLeft || (host.HeldUsePermit?.Invoke()??false))){player.controlUseItem=false;player.releaseUseItem=true;}
        }
        internal void Update()
        {
            if(!Active)return;
            // An outer update without input/world entry keeps the existing
            // selected-item lease, but real context/source changes still end it.
            if(!Admitted(player,true) || !SameSource() || !ExtractionMachine.Valid(player,material,machine.X,machine.Y))Cancel();
            if(player.selectedItem!=slot || !player.selectedItemState.HasActiveOverride && player.selectedItemState.CanChangeSelectedItemImmediately)Retire(false);
        }
        internal void Reset(bool fresh){Retire(true);nextProbe=0;yieldingTools=false;machineCached=false;machineTiles=null;if(fresh){Failure=null;interrupted.Clear();}}
        private void Retire(bool returnSelection)
        {
            if(player==null)return;if(returnSelection)Cancel();RestoreMouse();
            host.Items.Ownership.EndUse(session,token);player=null;material=null;token=0;inCheck=false;
        }
        private void RestoreMouse()
        {
            if(!borrowed)return;borrowed=false;
            if(Main.mouseX==ownMouseX)Main.mouseX=mouseX;if(Main.mouseY==ownMouseY)Main.mouseY=mouseY;
            if(Main.mouseLeft && PlayerInput.MouseInfo.LeftButton==ButtonState.Released)Main.mouseLeft=mouseLeft;
            // Discovery can fail or select a new object after Begin. Restore
            // against the values actually written, never the discovery cache.
            if(Player.tileTargetX==ownTargetX)Player.tileTargetX=targetX;if(Player.tileTargetY==ownTargetY)Player.tileTargetY=targetY;
        }
    }
}
