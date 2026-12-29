using System;
using JueMingR.Features.Fishing;
using JueMingR.TerrariaHost.Tools;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Fishing
{
    internal enum FishingPhase { Idle, Waiting, PullRequested, Returning, RecastReady, CastRequested, Cutting }
    internal sealed class FishingSession
    {
        private readonly HostFishing host;
        private Player player,lastPlayer;
        private Item rod,lastRod;
        private int rodSlot,rodType,life,lastSlot;
        private long generation,selection,lastGeneration,nextSession,operation,borrow;
        private long fallBorrow;
        private Vector2 target,lastTarget;
        private Point? chumCell;
        private bool chumTried;
        private bool manualCast,used,pullConsumed,newCast,truffle,lastTruffle;
        private ulong entered;
        private readonly FishingBobber[] owned=new FishingBobber[Main.maxProjectiles];
        private readonly bool[] pullable=new bool[Main.maxProjectiles];
        private int ownedCount,cutKey;
        private long cutBite=-1;
        internal FishingPhase Phase {get;private set;}
        internal bool Active {get{return Phase!=FishingPhase.Idle;}}
        internal long Token {get;private set;}
        internal long PullToken {get{return pullConsumed?operation:0;}}
        internal Vector2 Target {get{return target;}}
        internal Item Rod {get{return rod;}}
        internal bool InLiquid {get;private set;}
        internal int Liquid {get;private set;}
        internal bool StorageSession {get{return Active && Identity() && player.statLife>=life && host.KeepsSession;}}
        // Update ends these phases without inspecting a bobber. Don't wake
        // the full projectile scan once more on a failed or disabled setting.
        // Already consumed casts and pulls retain their settlement path.
        private bool StopForSettings => (Phase==FishingPhase.Waiting || Phase==FishingPhase.RecastReady) && !host.KeepsSession;
        internal bool NeedsObservation {get{return Active?!StopForSettings && !Tools.Fishing.Active:host.NeedsSession && PendingCastIdentity();}}
        // FocusHelper asks before HandleInput. No world-step permission or
        // stale gamePaused may veto the demand needed to advance that world.
        internal bool WantsBackground {get{return host.KeepsSession && host.Settings.Value.Auto && (!host.Settings.Busy || host.Settings.Requested.Auto) &&
            (Active?Identity() && player.statLife>=life:PendingCastIdentity()) &&
            Tools.CanRetainFishingUse(host.Player,true) && (Tools.CanFishingInterface?.Invoke()??true);}}
        internal FishingSession(HostFishing host)
        {
            this.host=host;
            Tools.Items.World.SaleRestored+=AfterRejectedSale;
        }
        private void AfterRejectedSale(int slot,Item previous,Item restored)
        {
            if(restored.fishingPole<=0 || restored.stack<=0)return;
            // A native rollback clones the same slot. Only rebind a rod we
            // still own. Selection, generation and cast checks remain live.
            if(Active && ReferenceEquals(player,host.Player) && generation==Tools.Runtime.Generation &&
                selection==Tools.SelectionIntent && rodSlot==slot && ReferenceEquals(previous,rod) && restored.type==rodType)
                rod=restored;
            if(manualCast && ReferenceEquals(lastPlayer,host.Player) && lastGeneration==Tools.Runtime.Generation &&
                lastSlot==slot && lastPlayer.selectedItem==slot && ReferenceEquals(previous,lastRod))lastRod=restored;
        }
        private HostTools Tools {get{return host.Tools;}}
        private bool PendingCastIdentity()
        {return manualCast && ReferenceEquals(lastPlayer,host.Player) && lastGeneration==Tools.Runtime.Generation && lastSlot>=0 && lastSlot<50 &&
            ReferenceEquals(lastPlayer.inventory[lastSlot],lastRod) && lastPlayer.selectedItem==lastSlot && !lastPlayer.dead && lastRod.stack>0 && lastRod.fishingPole>0;}
        private bool Identity()
        {return player!=null && ReferenceEquals(player,host.Player) && generation==Tools.Runtime.Generation && selection==Tools.SelectionIntent && rodSlot>=0 && rodSlot<50 && ReferenceEquals(player.inventory[rodSlot],rod) && rod.type==rodType && rod.stack>0 && rod.fishingPole>0 && !player.dead;}
        internal bool Protect(Item item){return Active && Identity() && ReferenceEquals(item,rod);}
        internal void ObserveUse(Player p,Item item)
        {
            if(!ReferenceEquals(p,host.Player) || item==null || item.fishingPole<=0 || Tools.Use.InNativeUse || !PlayerInput.Triggers.Current.MouseLeft)return;
            // A native new use arms only a manual first cast. Pull has no
            // StartActualUse callback and takes control in BeforeNativePull.
            Stop();host.Observation.Invalidate();
            if(p.selectedItem<0 || p.selectedItem>=50 || FishingBorrow.HasBobber(p))return;
            lastPlayer=p;lastRod=item;lastSlot=p.selectedItem;lastTarget=Main.MouseWorld;lastGeneration=Tools.Runtime.Generation;manualCast=true;
            lastTruffle=p.GetFishingConditions().BaitItemType==Terraria.ID.ItemID.TruffleWorm;
        }
        internal void ObserveCreated(Player p,Projectile projectile)
        {
            if(!ReferenceEquals(p,player) || !Active || Phase!=FishingPhase.CastRequested || !Tools.Use.Is(ToolKind.FishingCast) || !projectile.bobber || projectile.owner!=p.whoAmI || (int)projectile.key==-1)return;
            newCast=true;host.Observation.Invalidate();
        }
        internal void Update()
        {
            if(!Active)
            {
                if(!PendingCastIdentity()){manualCast=false;return;}
                if(!host.NeedsSession)return;
                for(int i=0;i<host.Observation.Count;i++)if(host.Observation.Bobbers[i].InLiquid)
                {
                    player=lastPlayer;rod=lastRod;rodSlot=lastSlot;rodType=rod.type;generation=lastGeneration;selection=Tools.SelectionIntent;
                    target=lastTarget;life=player.statLife;Token=++nextSession;Phase=FishingPhase.Waiting;manualCast=false;truffle=lastTruffle;Snapshot();Prompt(true,false);break;
                }
                if(!Active)
                {
                    // A completed native use with no surviving bobber is a
                    // failed/retired cast, not an indefinite discovery task.
                    // Airborne bobbers remain observable for any flight time.
                    if(host.Observation.Count==0 && lastPlayer.itemAnimation==0)manualCast=false;
                    return;
                }
            }
            if(!Identity()){End(player!=null && !player.dead && ReferenceEquals(player,host.Player) && generation==Tools.Runtime.Generation);return;}
            if(player.statLife<life){Stop();return;}life=player.statLife;
            if(StopForSettings){Stop();return;}
            bool borrowed=Tools.Fishing.Active;
            if(borrowed)
            {borrow=Tools.Fishing.Token;return;}
            if(borrow!=0)
            {
                long previous=borrow;borrow=0;
                if(Tools.Fishing.Token!=previous || Tools.Fishing.Phase!=FishingBorrowPhase.Completed || host.Observation.Count==0){Stop();return;}
                Snapshot();Phase=FishingPhase.Waiting;
            }
            bool fallSelection=Tools.FallRescue?.CobwebSelection(player)??false;
            if(fallSelection)fallBorrow=Tools.FallRescue.CobwebOperation;
            else if(fallBorrow!=0)fallBorrow=0;
            if(player.selectedItem!=rodSlot && !fallSelection && !(Tools.Use.Active && (Tools.Use.Intent.SelectionOnly || Tools.Use.Intent.Kind==ToolKind.FishingChum || Tools.Use.Intent.Kind< ToolKind.FishingPull)) && !Tools.Items.ReturningSelection){End(true);return;}
            InLiquid=false;
            for(int i=0;i<host.Observation.Count;i++)if(host.Observation.Bobbers[i].InLiquid)
            {InLiquid=true;var b=host.Observation.Bobbers[i].Projectile;Liquid=b.lavaWet?3:b.honeyWet?2:1;break;}
            if(Phase==FishingPhase.Waiting)
            {
                if(host.Observation.Count==0)
                {
                    // The exact rescue's non-rod may naturally retire bobbers.
                    // Observe that loss, then use normal recast admission after
                    // return. Never fake a pull receipt/product or preserve a
                    // session across an ordinary manual weapon switch.
                    if(fallSelection && fallBorrow>0 && host.Settings.Value.Auto && host.KeepsSession)
                    {Phase=FishingPhase.RecastReady;entered=Tools.Tick;return;}
                    End(true);return;
                }
                Snapshot();return;
            }
            // Pauses do not erase observed consumption or authorize a new use.
            if(Phase==FishingPhase.Returning || Phase==FishingPhase.Cutting)
            {
                if(!AnyOwned())
                {
                    if(!host.KeepsSession || !host.Settings.Value.Auto || host.Settings.Busy && !host.Settings.Requested.Auto){Stop();return;}
                    if(Phase==FishingPhase.Cutting && Tools.Use.Active && Tools.Use.Intent.Kind==ToolKind.FishingCut)Tools.Use.Cancel();
                    Phase=FishingPhase.RecastReady;entered=Tools.Tick;
                }
                else if(Tools.Tick-entered>=600){Stop();host.Report("本次鱼竿操作未能确认结束，已停止自动重抛。");}
            }
        }
        private void Snapshot()
        {ownedCount=host.Observation.Count;Array.Copy(host.Observation.Bobbers,owned,ownedCount);}
        private bool AnyOwned(){for(int i=0;i<ownedCount;i++)if(FishingObservation.Live(owned[i],player))return true;return false;}
        private bool Ready()
        {return Active && Identity() && host.Ready && host.Settings.Value.Auto && (Tools.CanFishingInterface?.Invoke()??true) && !Tools.Fishing.Active && Tools.Admit(player,true) && !PlayerInput.Triggers.Current.MouseLeft && !player.selectedItemState.HasBufferedChange;}
        private bool AnyCurrent(){return FishingBorrow.HasBobber(player);}
        // Only a genuine native bite authorizes the following gap. Store its
        // wet cell before the bobber moves back; never aim at the cursor as
        // though it were the actual pond, or cut a line just to throw chum.
        private void RememberPond()
        {
            chumTried=false;chumCell=null;
            if(!host.Settings.Value.Chum || truffle)return;
            for(int i=0;i<host.Observation.Count;i++)
            {
                var b=host.Observation.Bobbers[i];
                if(!b.InLiquid || b.Projectile.ai[1]>=0 || !FishingObservation.Live(b,player))continue;
                chumCell=b.Projectile.Center.ToTileCoordinates();
                break;
            }
        }
        private static bool OrdinaryBait(Player p)
        {
            var conditions=p.GetFishingConditions();
            return conditions.BaitPower>0 && conditions.BaitItemType!=Terraria.ID.ItemID.TruffleWorm;
        }
        private ToolIntent ChooseChum(Player p)
        {
            if(chumTried || !host.Settings.Value.Chum || !chumCell.HasValue)return null;
            chumTried=true;
            Point cell=chumCell.Value;
            for(int i=0;i<(Main.playerInventory?10:50);i++)
            {
                Item source=p.inventory[i];
                if(source==null || source.type!=Terraria.ID.ItemID.ChumBucket || !Tools.Candidate(p,i))continue;
                if(!OrdinaryBait(p) || !FishingChum.TryPlan(p,i,cell,out Vector2 aim))return null;
                int slot=i;
                long token=++operation;
                // Use the same override as the rod. A failure/declined press
                // consumes this opportunity, never the recast itself. Selection
                // and native animation return before Choose may run again.
                var intent=new ToolIntent{Kind=ToolKind.FishingChum,Slot=slot,Target=aim,HeldInventory=true};
                intent.Valid=()=>operation==token && Phase==FishingPhase.RecastReady && Ready() &&
                    host.Settings.Value.Chum && ReferenceEquals(p.inventory[slot],source);
                intent.CommitPress=()=>!AnyCurrent() && OrdinaryBait(p) && !p.inventoryChestStack[slot] &&
                    !Tools.Items.World.ManualMaterials.Contains(source) && FishingChum.TryCommit(p,slot,cell,out intent.Target);
                return intent;
            }
            return null;
        }
        internal ToolIntent Choose(Player p)
        {
            if(!ReferenceEquals(p,player) || !Ready() || p.selectedItem!=rodSlot)return null;
            if(Phase==FishingPhase.RecastReady)
            {
                if(AnyCurrent()){Stop();return null;}
                var chum=ChooseChum(p);if(chum!=null)return chum;
                long token=++operation;return new ToolIntent{Kind=ToolKind.FishingCast,Slot=rodSlot,Target=target,HeldInventory=true,
                    Valid=()=>operation==token && Ready() && (Phase==FishingPhase.RecastReady || Phase==FishingPhase.CastRequested) && !AnyCurrent(),
                    Admitted=()=>{Phase=FishingPhase.CastRequested;used=newCast=false;entered=Tools.Tick;},
                    Used=()=>{used=true;Tools.Fishing.RecordOwnedCast(player,rod,target);},
                    Completed=(started,unknown)=>
                    {
                        if(operation!=token || !Active)return;
                        if(unknown || !started || !used || !newCast){Stop();if(unknown || started)host.Report("本次重抛结果未确认，已停止自动钓鱼。");return;}
                        host.Observation.Invalidate();host.Observation.Read(player);Snapshot();Phase=FishingPhase.Waiting;pullConsumed=false;
                    }};
            }
            if(Phase!=FishingPhase.Waiting)return null;
            bool bite=false;FishingBobber refused=default(FishingBobber);bool reject=false;
            bool sonar=false;for(int i=0;i<player.buffType.Length;i++)if(player.buffType[i]==122 && player.buffTime[i]>0){sonar=true;break;}
            for(int i=0;i<host.Observation.Count;i++)
            {
                var b=host.Observation.Bobbers[i];if(!FishingObservation.Live(b,p) || !b.InLiquid || b.Projectile.ai[1]>=0)continue;
                bite=true;FishKey? key=b.Candidate;
                string name=key.HasValue?(key.Value.Kind==FishKind.Item?Lang.GetItemNameValue(key.Value.Id):Lang.GetNPCNameValue(key.Value.Id)):null;
                bool crate=key.HasValue && key.Value.Kind==FishKind.Item && Terraria.ID.ItemID.Sets.IsFishingCrate[key.Value.Id];
                bool quest=key.HasValue && key.Value.Kind==FishKind.Item && !Main.anglerQuestFinished && Main.anglerQuest>=0 && Main.anglerQuest<Main.anglerQuestItemNetIDs.Length && Main.anglerQuestItemNetIDs[Main.anglerQuest]==key.Value.Id;
                if(!FishFilter.Keep(host.Settings.Value,key,name,sonar,crate,quest)){reject=true;refused=b;}
            }
            if(!bite)return null;
            if(reject)
            {
                if(!host.Settings.Value.Cut || cutKey==refused.Key && cutBite==refused.Bite)return null;
                for(int i=0;i<50;i++)if(i!=rodSlot && player.inventory[i]!=null && player.inventory[i].fishingPole<=0 && !Tools.Items.Ownership.IsProtected(i) && !player.inventoryChestStack[i])
                {
                    int slot=i;long token=++operation;int key=refused.Key;long serial=refused.Bite;
                    return new ToolIntent{Kind=ToolKind.FishingCut,Slot=slot,SelectionOnly=true,Target=target,HeldInventory=true,
                        Valid=()=>operation==token && Ready() && (Phase==FishingPhase.Waiting || Phase==FishingPhase.Cutting) && AnyOwned(),
                        Refresh=()=>Active && Phase==FishingPhase.Cutting && AnyOwned(),
                        Admitted=()=>{RememberPond();cutKey=key;cutBite=serial;Phase=FishingPhase.Cutting;entered=Tools.Tick;pullConsumed=false;},
                        Completed=(started,unknown)=>{if(operation!=token || !Active)return;if(unknown)Stop();else if(Phase==FishingPhase.Cutting){Phase=AnyOwned()?FishingPhase.Waiting:FishingPhase.RecastReady;}}};
                }
                return null;
            }
            long pull=++operation;
            return new ToolIntent{Kind=ToolKind.FishingPull,Slot=rodSlot,Target=target,HeldInventory=true,
                Valid=()=>operation==pull && Ready() && (Phase==FishingPhase.Waiting || Phase==FishingPhase.PullRequested) && AnyOwned(),
                Admitted=()=>{RememberPond();Snapshot();Phase=FishingPhase.PullRequested;used=pullConsumed=false;entered=Tools.Tick;},Used=()=>used=true,
                Completed=(started,unknown)=>{if(operation==pull && Active && (unknown || !pullConsumed)){Stop();if(unknown)host.Report("本次收竿结果未确认，已停止自动钓鱼。");}}};
        }
        // Before the native pull, freeze eligible bobbers for this operation.
        // This snapshot alone grants neither pull confirmation nor product ownership.
        internal long BeforeNativePull(Player p,Item item)
        {
            if(ReferenceEquals(p,player) && item!=null && item.fishingPole>0 && !Tools.Use.InNativeUse && PlayerInput.Triggers.Current.MouseLeft && AnyCurrent())
            {End(true);return 0;}
            if(!ReferenceEquals(p,player) || Phase!=FishingPhase.PullRequested || !Tools.Use.Is(ToolKind.FishingPull) || !Tools.Use.ActionValid)return 0;
            for(int i=0;i<ownedCount;i++)pullable[i]=FishingObservation.Live(owned[i],p) && owned[i].Projectile.ai[0]<1;
            return operation;
        }
        internal void NativePulled(Player p,long token)
        {
            // Called after the original pull returns; a use receipt alone
            // cannot create storage qualification without this transition.
            // Native TryStartUse pulls first and returns false when bobbers
            // exist, so an ordinary successful pull never calls StartActualUse.
            // Confirm its own original consumer transition, not animation/use.
            if(token==0 || token!=operation || !ReferenceEquals(p,player) || Phase!=FishingPhase.PullRequested || !Tools.Use.Is(ToolKind.FishingPull))return;
            for(int i=0;i<ownedCount;i++)if(pullable[i] && FishingObservation.Live(owned[i],p) && owned[i].Projectile.ai[0]>=1)
            {pullConsumed=true;Phase=FishingPhase.Returning;entered=Tools.Tick;return;}
        }
        internal bool OwnsProduct(Player p,Projectile b)
        {
            if(!ReferenceEquals(p,player) || !Identity() || !pullConsumed || Phase!=FishingPhase.Returning)return false;
            for(int i=0;i<ownedCount;i++)if(pullable[i] && ReferenceEquals(owned[i].Projectile,b) && owned[i].Key==(int)b.key)return true;return false;
        }
        internal void Stop()
        {End(false);}
        internal void ManualSelection(){End(true);}
        private void Prompt(bool start,bool naturalEnd)
        {
            // Preserve the four Legacy session-edge messages. "鲨猪啦！" is
            // a playful end notice, never evidence that a boss was spawned.
            // Our owned cuts, rethrows and tool loans keep the same token.
            var feedback=Tools.Feedback;if(feedback==null)return;long token=Token;
            string text=start?(truffle?"开始鲨猪":"开始钓鱼"):(truffle && naturalEnd?"鲨猪啦！":"停止钓鱼");
            feedback.Show("fishing.session",text,start,()=>Token==token && Active==start,feedback.Capture());
        }
        private void End(bool natural)
        {
            bool wasActive=Active;
            Phase=FishingPhase.Idle;manualCast=false;chumCell=null;chumTried=false;InLiquid=false;Liquid=0;borrow=fallBorrow=0;pullConsumed=false;
            if(wasActive)Prompt(false,natural);
            if(Tools.Use.Active && Tools.Use.Intent.Kind>=ToolKind.FishingPull)Tools.Use.Cancel();
            Array.Clear(owned,0,ownedCount);ownedCount=0;player=null;rod=null;
        }
        internal void Reset(){Stop();lastPlayer=null;lastRod=null;cutBite=-1;operation++;}
    }
}
