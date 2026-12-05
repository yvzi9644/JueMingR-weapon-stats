using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using JueMingR.Platform.Runtime;
using JueMingR.Infrastructure.Companions;
using JueMingR.TerrariaHost.Combat;
using JueMingR.TerrariaHost.Recovery;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.IO;
using JueMingR.TerrariaHost.Onboarding;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions : IRuntimeFeature,IDisposable
    {
        internal struct DropInventorySpace
        {
            private Player player;
            private uint checkedAt;
            private int emptySlot;

            internal bool CanPull(Player current, WorldItem item)
            {
                if (!item.inner.uniqueStack)
                {
                    if (!ReferenceEquals(current, player) || checkedAt != Main.GameUpdateCount)
                    {
                        player = current;
                        checkedAt = Main.GameUpdateCount;
                        emptySlot = -1;
                        for (int slot = 0; slot < CompanionBehavior.MainInventorySlots; slot++)
                            if (current.inventory[slot].type == 0) { emptySlot = slot; break; }
                    }
                    // The original ItemSpace accepts a normal drop as soon as
                    // it finds a genuinely empty main-bag slot. Recheck that
                    // live slot for every drop; an item arriving mid-update
                    // can fill it. Unique, full and changed bags use vanilla.
                    if (emptySlot >= 0 && current.inventory[emptySlot].type == 0)
                        return current.CanPullItem(item, new Player.ItemSpaceStatus(CanTakeItem: true));
                }
                return current.CanPullItem(item, current.ItemSpace(item));
            }
        }

        internal DropInventorySpace OwnerDropSpace;

        internal sealed class Actor
        {
            internal ulong ResolvedDepositSlots;
            internal bool? CraftResultEvidenceUpdate;
            internal CompanionConnection ExpiredCraftConnection;
            internal bool RecallAfterItemReceipt, RetiringForOwner;
            // A draining body still owns receipts and released native tails,
            // unlike Closing, but cannot originate another action.
            internal bool DrainingActions => RetiringForOwner || RecallAfterItemReceipt || Connection?.Finished == true;
            internal CompanionProfile Profile;internal Player Body,Previous;
            private CompanionProfile preferencesSource;
            private CompanionBehavior preferences;
            // The mutable edit copy belongs to CompanionProfile.Behavior. This
            // game-thread snapshot is only for readers and lasts one revision.
            internal CompanionBehavior Preferences
            {
                get
                {
                    if (!ReferenceEquals(preferencesSource, Profile))
                    { preferences = Profile.Behavior; preferencesSource = Profile; }
                    return preferences;
                }
            }
            internal readonly CompanionCombatState Combat = new CompanionCombatState();
            internal DropInventorySpace DropSpace;
            internal readonly CompanionSupplyState Supplies = new CompanionSupplyState();
            internal FishingActivity Fishing;
            internal TaskJob TaskWork;
            internal TaskTravel TaskTravel;
            internal TaskCombat TaskCombat;
            // A completed cease-fire belongs to the admitted goal across its
            // native attempts. Temporary combat and movement have separate owners.
            internal TaskJob TaskCeaseFire;
            internal Guid TaskControlId;
            internal TaskExecution ContinuousSiteFishing;
            internal TaskWorldHand TaskWorldHand;
            internal Dictionary<string,TargetTile> TaskTiles;
            internal Vector2? TaskLastFeet;
            internal readonly CompanionFishingLine FishingLine = new CompanionFishingLine();
            internal readonly ActorEnvironment Environment = new ActorEnvironment();
            internal FurnitureRecovery Furniture;
            internal int DyeSwapCounter;
            internal CompanionConnection Connection;internal long Generation;
            internal PasswordAttempt PasswordAttempt;
            internal bool Ready,SpawnSent,Closing,CloseCaptured;internal string Status="加入中",TerminalFailure;
            internal uint LastUpdate=UInt32.MaxValue,NextSave;internal Vector2 Aim;
            internal NPC Target;internal int TargetGeneration;
            internal JueMingR.Platform.Combat.NpcTrajectory AimTimeline;internal PredictionTerrain.CellLease AimTerrain;internal long AimRevision;
            internal JueMingR.Platform.Combat.PredictionPlayerMotion? AimPlayer;internal uint AimPlayerTick,AimPlayerAnchor;
            internal long LastAimAttempt;
            internal ulong LastNavigationGrant;
#if DEBUG
            internal uint LastNavigationRequestStep = UInt32.MaxValue;
#endif
            internal CompanionBehaviorHost Behavior=new CompanionBehaviorHost();
            internal readonly CompanionMobilityState Mobility = new CompanionMobilityState();
            internal CompanionAutoTeleport AutoTeleport;
            internal uint AutoTeleportDelayedAt, AutoTeleportDelay;
            internal uint LastRecallSubmission;
            internal long LastRecallGeneration;
            internal bool LastRecallWasAutomatic;
            internal bool HasAim;
            internal bool Dirty,Faulted,WasUsing;
            internal bool DeathObserved,PermanentDeathPending,TileReachPending;
            internal bool TeamPending,TeamSavePending;
            internal uint NextTeamPublish;
            internal long TeamSession,TeamGeneration;
            internal CompanionConnection TeamConnection;
            internal readonly MinionRespawner Minions=new MinionRespawner();
            internal readonly Dictionary<int,WorldItem> PersonalItems=new Dictionary<int,WorldItem>();
            internal uint PersonalItemsStep=UInt32.MaxValue;
            internal readonly Dictionary<int,byte[]> InitialNpc=new Dictionary<int,byte[]>(),InitialNpcBuffs=new Dictionary<int,byte[]>();
            internal readonly Dictionary<int,byte[]> InitialNpcHousing=new Dictionary<int,byte[]>();
            internal readonly Dictionary<int,uint> InitialNpcTicks=new Dictionary<int,uint>();
            internal bool InitialNpcComplete;
            internal int[] SyncType,SyncStack,SyncPrefix,SyncBuffType,SyncBuffTime;
            internal bool[] SyncFavorite;
            internal int SyncLife=int.MinValue,SyncLifeMax=int.MinValue;
            internal int[] NetworkSlotIds;
            internal int ReservedSlot=-1;
            internal long PrimarySlotFence, PrimarySlotDeadline;
            internal bool PrimarySlotConfirmed, PrimarySlotSawJoin, BirthSubmitted, ReservedBodySpawned;
            internal int SyncMana=-1;internal uint NextPublish;
            internal readonly SourceFlow WorldSource=new SourceFlow();
            internal readonly Queue<object> PendingStrikes=new Queue<object>();
            internal readonly Dictionary<int,PredictedNpc> NpcViews=new Dictionary<int,PredictedNpc>();
        }
        private readonly CompanionProfiles profiles;
        private readonly CompanionSteamBridge steam=new CompanionSteamBridge();
        private readonly Dictionary<Guid,Actor> actors=new Dictionary<Guid,Actor>();
        private Actor joiningFeedback;
        private readonly Dictionary<Player,Actor> bodies=new Dictionary<Player,Actor>();
        private readonly Dictionary<int,Actor> slots=new Dictionary<int,Actor>();
        private readonly Dictionary<Guid,Player> previews=new Dictionary<Guid,Player>();
        private readonly Dictionary<Guid,long> previewRevisions=new Dictionary<Guid,long>();
        private readonly Dictionary<Guid,string> states=new Dictionary<Guid,string>();
        private readonly HashSet<Guid> resetAfterRecall=new HashSet<Guid>();
        private readonly NpcPredictionSource prediction=new NpcPredictionSource();
        private readonly JueMingR.Features.Combat.CombatPredictionWork work=new JueMingR.Features.Combat.CombatPredictionWork(2);
        private object world;private Player owner;private long session;private int planningTurn;private uint planningStep=UInt32.MaxValue,aimStep;
        private CompanionOwnerTrail ownerTrail;
        private long ownerWarpRevision;
        private Actor planningActor;
        private long planningSession;
        private long navigationPlanningSession;
        private uint navigationPlanningStep = UInt32.MaxValue;
        private Actor tacticalPlanningActor;
        private uint tacticalPlanningTurn;

        // An initialized frame may grant no actor. Explicitly require the
        // current session and qualified owner even if an actor retired or
        // became incapacitated after the grant. Native receipts still pump.
        private bool HasTaskSearchGrant(Actor actor) => planningSession == session && planningStep == Main.GameUpdateCount &&
            ReferenceEquals(planningActor, actor) && PlanningEligible(actor);

        private static bool PlanningEligible(Actor actor) => actor != null && actor.Ready && !actor.Closing && !actor.DrainingActions &&
            !actor.Faulted && actor.Body.active && !actor.Body.dead && !actor.Body.CCed;

        private void EnsureTaskSearchFrame()
        {
            if (planningSession == session && planningStep == Main.GameUpdateCount) return;
            planningStep = Main.GameUpdateCount;
            planningSession = session;
            // Body control precedes Main.Update's postfix in the real game.
            // Whichever stage enters first shares this one grant with the other.
            planningActors.Clear();
            foreach (var actor in actors.Values)
                if (PlanningEligible(actor)) planningActors.Add(actor);
            planningActor = planningActors.Count == 0 ? null : planningActors[(int)((uint)planningTurn++ % (uint)planningActors.Count)];
            planningActors.Clear();
        }
        private readonly List<Actor> planningActors = new List<Actor>();
        private readonly NavigationWorld navigationWorld = new NavigationWorld();
        private readonly NavigationBudget navigationBudget = new NavigationBudget(2600, 96, 48);
        private ulong navigationGrant;
        private bool navigationActive;
#if DEBUG
        internal NavigationBudget NavigationBudgetOverride = null;
#endif
        private long aimAttempt;
        private uint aimSelectionStep=UInt32.MaxValue;
        private Actor aimSelected;
        private bool failed;private Guid savingCreation;
        private PlayerFileData ownerArchiveFile;
        private string ownerArchivePath;
        private RemoteServer ownerArchivePrimary;
        private object ownerArchiveSocket;
        private bool ownerArchiveCloud, archiveRetiring;
        private static readonly IReadOnlyList<CompanionProfile> EmptyProfiles = Array.Empty<CompanionProfile>();
        internal string Feedback {get;private set;}="";
        internal IReadOnlyList<CompanionProfile> Profiles => ArchiveIdentityCurrent() ? profiles.Profiles : EmptyProfiles;
        internal string ProfileLabel(CompanionProfile profile) => ProfileLabel(profile.Id, profile.Name);
        internal string ProfileLabel(CompanionDeletion deletion) => ProfileLabel(deletion.ProfileId, deletion.Name);
        private string ProfileLabel(Guid id, string name)
        {
            // Captions can disambiguate old names without changing the saved
            // name or using a label as the key for a profile command.
            string key = null;
            int prefix = 6;
            foreach (var other in profiles.Profiles) Disambiguate(other.Id, other.Name);
            foreach (var other in profiles.Deletions) Disambiguate(other.ProfileId, other.Name);
            return key == null ? name : name + " · " + key.Substring(0, prefix);

            void Disambiguate(Guid other, string otherName)
            {
                if (other == id || !String.Equals(name, otherName, StringComparison.OrdinalIgnoreCase)) return;
                if (key == null) key = id.ToString("N");
                string candidate = other.ToString("N");
                while (prefix < key.Length && String.CompareOrdinal(key, 0, candidate, 0, prefix) == 0) prefix++;
            }
        }
        internal bool CanCreate => ArchiveIdentityCurrent() && profiles.CanCreate;
        internal bool CanRetryArchive => ArchiveIdentityCurrent() && profiles.LoadError != null && !profiles.Loading;
        internal string ArchiveNotice => failed ? Feedback :
            archiveRetiring ? "正在收回上一名角色的队友。" :
            !ArchiveIdentityCurrent() ? "当前角色没有可用的本地或云端档案身份。" :
            profiles.Loading ? "正在读取队友档案。" : profiles.Error;
        internal void RetryArchive()
        {
            if (!CanRetryArchive) return;
            Result(true, "");
            profiles.RetryLoad();
        }
        public bool Enabled {get{return !failed;}}
        internal HostCompanions(string gameDirectory, bool modelChatAvailable = true)
        {
            this.modelChatAvailable = modelChatAvailable;
            profiles=new CompanionProfiles(new FileCompanionArchive(gameDirectory));
            try{CompanionHooks.Install(this);CompanionProfiles.InstallSerializationHooks(CompanionHooks.Harmony);}
            catch(Exception e){CompanionHooks.Uninstall();failed=true;Feedback="AI队友原生接口不可用："+e.GetBaseException().Message;}
            AppDomain.CurrentDomain.ProcessExit+=Exit;
        }
        internal Player GetBody(Guid id)
        {
            var profile=Find(id);if(profile==null || HasUnconfirmedStorageProfile(profile))return null;
            Actor a;if(actors.TryGetValue(id,out a))return a.Body;
            Player p;long revision;if(previews.TryGetValue(id,out p) && previewRevisions.TryGetValue(id,out revision) && revision==profile.Revision)return p;
            try{p=profiles.LoadBody(profile);previews[id]=p;previewRevisions[id]=profile.Revision;return p;}catch(Exception e){Feedback=e.Message;return null;}
        }
        internal string Status(Guid id)
        {
            var profile=Find(id);if(profile==null)return "";
            actors.TryGetValue(id,out var actor);
            if(profiles.SaveFailed(id))return (actor?.TerminalFailure==null?"":actor.TerminalFailure+"；")+"保存失败，请重试";
            if(actor?.RecallAfterItemReceipt==true && !actor.Closing)return RecallSettlementMessage;
            if(HasUnconfirmedStorageProfile(profile))return FishingDepositUnconfirmedMessage;
            if(profile.CraftResultUnconfirmed && !profile.PermanentlyDead && (actor==null || !taskCrafts.ContainsKey(actor)))
                return CraftUnconfirmedMessage;
            return actor!=null?actor.Status:profile.PermanentlyDead?"已永久死亡":states.TryGetValue(id,out var state)?state:"已收回";
        }
        internal bool HasUnconfirmedStorage(Guid id) => Find(id) is CompanionProfile profile && HasUnconfirmedStorageProfile(profile);
        private bool HasUnconfirmedStorageProfile(CompanionProfile profile)
        {
            // A durable pre-send revision is not yet an unresolved offline
            // deposit. Its living owner still protects the exact slots.
            ulong mask = profile.FishingDepositUnconfirmedSlots;
            if (mask == 0) return false;
            return !actors.TryGetValue(profile.Id, out var a) || a.Closing || (ArchivedStorageSlots(a) & ~LiveStorageSlots(a)) != 0;
        }
        internal bool IsJoined(Guid id){return Find(id)!=null && actors.ContainsKey(id);}
        internal long ActivationGeneration(Guid id){Actor a;return Find(id)!=null && actors.TryGetValue(id,out a)?a.Generation:0;}
        internal bool CanTransfer(Guid id){Actor a;return Find(id)!=null && actors.TryGetValue(id,out a) && a.Ready && !a.Closing && !a.DrainingActions && a.Body.active && !a.Body.dead && !a.Profile.PermanentlyDead && !HasUnconfirmedStorageProfile(a.Profile);}
        private CompanionProfile Find(Guid id){return ArchiveIdentityCurrent()?profiles.Find(id):null;}
        private bool Result(bool value,string text){joiningFeedback=null;Feedback=text;return value;}
        private void RetireJoinFeedback(Actor actor)
        {
            // A progress message belongs to the exact pending activation, not
            // every actor or a timeout. Never erase a newer operation or error.
            if (!ReferenceEquals(joiningFeedback,actor)) return;
            joiningFeedback=null;
            if (Feedback=="正在加入人物。") Feedback="";
        }
        internal bool Create(string name)
        {
            if(!CanCreate)return Result(false,ArchiveNotice??"队友档案尚未就绪。");
            try{return Created(profiles.Create(name,Main.GameMode==3));}catch(Exception e){return Result(false,e.Message);}
        }
        private bool Created(CompanionProfile profile)
        {savingCreation=profile.Id;LastCreatedId=profile.Id;return Result(true,"正在保存新人物。");}
        internal bool Join(Guid id)
        {
            if(failed || !ArchiveIdentityCurrent())return Result(false,"当前不能加入队友。");
            if(actors.ContainsKey(id))return Result(false,"该人物已加入或正在加入。");var profile=Find(id);if(profile==null)return Result(false,"人物不存在。");
            if(profile.FishingDepositUnconfirmedSlots!=0)return Result(false,FishingDepositUnconfirmedMessage);
            if(profile.PermanentlyDead)return Result(false,"该人物已永久死亡。清空配置后可重新创建身体。");
            long reservation=0;
            try
            {
                long generation;if(!profiles.TryReserve(profile,out generation))return Result(false,profiles.Error);
                reservation=generation;
                var body=profiles.LoadBody(profile);
                if((body.difficulty==3)!=(Main.GameMode==3)){profiles.Release(profile,generation);return Result(false,"旅行人物与当前世界模式不兼容。");}
                var a=new Actor{Profile=profile,Body=body,Generation=generation,Aim=body.Center};actors.Add(id,a);previews.Remove(id);
                if(Main.netMode==0)
                {
                    int slot=-1;for(int i=0;i<Main.maxPlayers;i++)if(i!=Main.myPlayer && !Main.player[i].active){slot=i;break;}
                    if(slot<0)throw new InvalidOperationException("没有空闲玩家槽位。");
                    Attach(a,slot);Spawn(a,PlayerSpawnContext.SpawningIntoWorld);profiles.BeginPlay(body);a.Ready=true;a.Status="跟随中";
                }
                else if(Main.netMode==1)
                {
                    StartConnectionAttempt(a, null);
                }
                else throw new InvalidOperationException("当前运行模式不支持队友。");
                if(a.Ready)return Result(true,"");
                Result(true,"正在加入人物。");joiningFeedback=a;return true;
            }
            catch(Exception e){Actor a;if(actors.TryGetValue(id,out a)){a.TerminalFailure=e.Message;Release(a,false);}else if(reservation!=0)profiles.Release(profile,reservation);return Result(false,e.Message);}
        }
        private void Attach(Actor a,int slot)
        {
            if(a.Profile.PermanentlyDead)throw new InvalidOperationException("已永久死亡的人物不能加入。");
            if(slot<0 || slot>=Main.maxPlayers || slot==Main.myPlayer || slots.ContainsKey(slot))throw new InvalidOperationException("服务器分配了冲突的玩家槽位。");
            CompanionHooks.RefreshVoidPickup(a.Body);
            a.Previous=Main.player[slot];a.Body.whoAmI=slot;a.Body.active=true;a.Body.ghost=false;Main.player[slot]=a.Body;
            if(a.NetworkSlotIds==null)a.NetworkSlotIds=NetworkSlots(a.Body);
            bodies.Add(a.Body,a);slots.Add(slot,a);
        }
        private const string RecallSettlementMessage = "正在等待联机物品操作结算，之后收回人物。";
        internal bool Recall(Guid id)
        {
            Actor a;if(Find(id)==null || !actors.TryGetValue(id,out a) || a.Closing)return Result(false,"人物已离线或正在收回。");
            if (a.Connection != null && (a.RecallAfterItemReceipt || CraftAwaiting(a) || FishDepositSubmitted(a) ||
                TaskChestCanStillReply(a) || a.Connection.Finished && !a.Connection.FinishedAndDrained))
            {
                // Closing now would retire the native receipt owner. Stop
                // new work but let this exact connection drain approved or
                // rejected replies, even if its transport has already ended.
                if (!a.RecallAfterItemReceipt)
                {
                    a.RecallAfterItemReceipt = true;
                    CancelItemGestureForActor(a);
                    a.FishingLine.Storage?.CancelQueued();
                    EndFishingActivity(a);
                    DrainCompanionInput(a);
                }
                return Result(true, RecallSettlementMessage);
            }
            return CloseActor(a,null);
        }
        internal void CloseFaultedBody(Actor actor,Exception failure)
        {
            actor.Faulted=true;
            // Detach before vanilla's next NPC pass can select a body whose
            // update has stopped. The ordinary close keeps save retry intact.
            if(!actor.Closing)CloseActor(actor,"人物更新失败："+failure.Message);
        }
        private bool CloseActor(Actor a,string failure)
        {
            bool firstClose = !a.Closing;
            if(failure!=null)a.TerminalFailure=failure;
            a.Closing=true;a.Body.controlUseItem=false;a.Body.channel=false;
            try
            {
                RetireTaskCraftConnection(a);
                RetireTaskForActor(a, "队友已收回或连接结束。");
                RetireWorldHand(a);
                a.TaskLastFeet = null;
                a.TaskTiles = null;
                InvalidateChatAction(a.Profile.Id, "队友已收回或停止活动，已撤回待执行的模型指令。");
                CancelUnsentFishStorage(a);
                EndFishingActivity(a, retire: true);
                ulong fishEvidence = FishingDepositEvidence(a);
                if (firstClose && a.ExpiredCraftConnection != null && ReferenceEquals(a.Connection, a.ExpiredCraftConnection))
                    a.TerminalFailure = (a.TerminalFailure == null ? "" : a.TerminalFailure + " ") + CraftUnconfirmedMessage;
                if (firstClose && fishEvidence != 0)
                    a.TerminalFailure = (a.TerminalFailure == null ? "" : a.TerminalFailure + " ") + "存鱼结果尚未确认，已保留涉及的背包格。";
                if(a.PermanentDeathPending){a.Profile=profiles.MarkPermanentDeath(a.Profile.Id,a.Generation);a.PermanentDeathPending=false;}
                RetireProjectiles(a);profiles.EndPlay(a.Body);
                CaptureActorState(a,fishingDepositUnconfirmedSlots:fishEvidence==0?(ulong?)null:fishEvidence);
                a.TeamSavePending=false;ItemCaptureSucceeded(a.Profile.Id);a.CloseCaptured=true;
                a.Status=a.TerminalFailure??"正在保存并收回";
                // Success here means the latest snapshot was accepted for
                // closing/retry, not that the original connection succeeded.
                // Its terminal cause remains independently visible after save.
                return Result(true,a.TerminalFailure??"正在保存并收回人物。");
            }
            catch(Exception e){a.Status=(a.TerminalFailure==null?"":a.TerminalFailure+"；")+"保存失败："+e.Message;return Result(false,a.Status);}
            finally
            {
                // A terminal flow cannot stay alive while an archive retry is
                // pending. Keep this one latest body/snapshot and activation
                // until accepted bytes are saved; never reconnect or relabel a
                // failure as a successful user recall when the writer completes.
                Detach(a);
            }
        }
        private void Detach(Actor a)
        {
            if (a.TaskWork != null || a.TaskTravel != null || a.TaskCombat != null)
                RetireTaskForActor(a, "队友身体已退出。");
            RetireWorldHand(a);
            a.TaskLastFeet = null;
            a.TaskTiles = null;
            RetireJoinFeedback(a);
            a.AutoTeleport=null;
            a.Environment.Tiles=null;
            a.Environment.PublishedConnection=null;
            a.TeamPending=false;a.TeamConnection=null;
            CancelCompanionItemOnce(a);
            CancelItemGestureForActor(a);
            if(ReferenceEquals(planningActor,a))planningActor=null;
            if(ReferenceEquals(tacticalPlanningActor,a))tacticalPlanningActor=null;
            if(ReferenceEquals(aimSelected,a)){aimSelected=null;aimSelectionStep=UInt32.MaxValue;}
            a.Minions.Clear();
            a.PersonalItems.Clear();
            a.InitialNpc.Clear();a.InitialNpcBuffs.Clear();a.InitialNpcTicks.Clear();a.InitialNpcHousing.Clear();
            ReleaseReservedSlot(a);
            RetireConnection(a);a.Connection=null;a.PasswordAttempt=null;a.Ready=false;var p=a.Body;
            if(p.whoAmI>=0 && p.whoAmI<Main.maxPlayers && ReferenceEquals(Main.player[p.whoAmI],p))
            {p.active=false;if(a.Previous!=null){a.Previous.active=false;Main.player[p.whoAmI]=a.Previous;}}
            bodies.Remove(p);Actor current;if(slots.TryGetValue(p.whoAmI,out current) && ReferenceEquals(current,a))slots.Remove(p.whoAmI);
            RetireObserver(a);a.NpcViews.Clear();a.PendingStrikes.Clear();
        }
        private void Release(Actor a,bool saved)
        {
            Detach(a);
            Guid id=a.Profile.Id;
            if(saved && resetAfterRecall.Remove(id))
            {
                try
                {
                    a.Profile=profiles.Reset(id,a.Generation);
                    if(Find(id)!=null)Feedback="配置已清空，正在保存。";
                    a.TerminalFailure=null;
                }
                catch(Exception error) { a.TerminalFailure=error.Message; }
            }
            // Offline presentation is loaded from saved base limits. The
            // former actor still has live equipment/buff-derived maxima.
            profiles.Release(a.Profile,a.Generation);actors.Remove(id);previews.Remove(id);previewRevisions.Remove(id);
            states[id]=a.Profile.PermanentlyDead?"已永久死亡":a.TerminalFailure??(saved?"已收回":"加入失败");
            if(actors.Count==0){prediction.EndWorld();CompanionThreatField.Reset();planningTurn=0;}
        }
        internal bool Reset(Guid id)
        {
            if(Find(id)==null)return false;
            if(actors.TryGetValue(id,out var actor) && actor.RetiringForOwner)
                return Result(false,"这名队友尚未收回，请保存后再清空配置。");
            InvalidateChatAction(id, "队友数据正在清空，已撤回待执行的模型指令。");
            if(actor!=null)
            {
                resetAfterRecall.Add(id);
                if(!actor.Closing) CloseActor(actor,null);
                return Result(true,"正在收回并清空配置。");
            }
            try{profiles.Reset(id);previews.Remove(id);states.Remove(id);return Result(true,"配置已清空，正在保存。");}catch(Exception e){return Result(false,e.Message);}
        }
        internal bool RestoreBehavior(Guid id){return SetBehavior(id,new CompanionBehavior());}
        internal bool SaveFailed(Guid id){Actor a;return Find(id)!=null && (HasPendingItemCapture(id) || profiles.SaveFailed(id) || actors.TryGetValue(id,out a) && (a.TeamSavePending || a.Closing && !a.CloseCaptured));}
        internal bool RetrySave(Guid id){if(Find(id)==null)return false;try{Actor a;if(actors.TryGetValue(id,out a) && a.Closing && !a.CloseCaptured)return CloseActor(a,a.TerminalFailure);if(HasPendingItemCapture(id))return RetryItemCapture(id);if(a!=null && a.TeamSavePending)return SaveTeam(a);profiles.RetrySave(id);return Result(true,"正在重试保存。");}catch(Exception e){return Result(false,e.Message);}}
        internal bool SetBehavior(Guid id,CompanionBehavior behavior) => ApplyBehavior(id, behavior, manual: true);
        private bool ApplyBehavior(Guid id,CompanionBehavior behavior,bool manual)
        {
            if (System.Threading.Thread.CurrentThread.ManagedThreadId != itemThread) return false;
            var profile = Find(id);
            if (profile == null) return false;
            try
            {
                if (actors.TryGetValue(id, out var fishingActor) && FishingActive(fishingActor) && behavior.Follow != fishingActor.Preferences.Follow)
                    return Result(false, "正在钓鱼");
                if (manual && (behavior.Follow != (profile.SettingValue(CompanionSetting.Follow) != 0) ||
                    behavior.AttackEnabled != (profile.SettingValue(CompanionSetting.Attack) != 0)))
                {
                    if (actors.TryGetValue(id, out var intentActor))
                        RetireTaskForActor(intentActor, "玩家已手动修改队友行为。", preserveCompleted: true);
                    InvalidateChatAction(id, "已采用手动行为设置，撤回待执行的模型指令。");
                }
                if (actors.TryGetValue(id, out var a) && !a.Closing)
                {
                    CaptureActorState(a, behavior);
                    a.AutoTeleport?.Configure(a.Preferences);
                }
                else if (a != null) return Result(false, "等待队友收回后再修改设置。");
                else profiles.SetBehavior(id, behavior);
                return Result(true, "");
            }
            catch (Exception e) { return Result(false, e.Message); }
        }
        public void OnSessionStarted()
        {
            // Runtime announces the new human immediately after the old end
            // edge. Preserve the previous fields while that exact flow drains.
            if(archiveRetiring)return;
            world=Main.ActiveWorldFileData;owner=Main.ActivePlayerFileData?.Player;session++;BeginPasswordSession();UpdateArchiveIdentity();
        }
        public void OnSessionEnded()
        {
            var next=Main.ActivePlayerFileData?.Player;
            if(!failed && !Main.gameMenu && world!=null && ReferenceEquals(world,Main.ActiveWorldFileData) &&
                ownerArchivePath!=null && next?.active==true && (archiveRetiring || !ReferenceEquals(owner,next)) &&
                OwnerArchivePrimaryCurrent() && CharacterIdentity.Path(out _)!=null)
            {
                BeginArchiveRetirement();
                return;
            }
            EndNativeWorld();
        }
        internal void EndNativeWorld(bool saveAndQuit = false)
        {
            // IngameOptions sets gameMenu before calling SaveAndQuit. The
            // explicit hook still owns the old archive and socket here.
            bool settleCraft = saveAndQuit && Main.netMode == 1 &&
                (ArchiveIdentityMatchesActiveFiles() || archiveRetiring && OwnerArchivePrimaryCurrent());
            RetireArchiveIdentity(settleCraft);
            PumpDukeFishing(retiring:true);
            SetFishingPage(Guid.Empty, Guid.Empty);
            navigationWorld.Reset();
            navigationActive=false;
            owner=null;world=null;taskNpcWitnesses.Clear();taskTalkItems.Clear();taskTalkItemOrder.Clear();EndPasswordSession();prediction.EndWorld();CompanionThreatField.Reset();EndRetiringConnectionSession();steam.Dispose();ClearWorldSources();
        }
        private void RetireArchiveIdentity(bool settleCraft)
        {
            if (settleCraft) SealWorldExitCraftReceipts();
            BeginArchiveRetirement();
            foreach (var actor in actors.Values.ToArray())
            {
                if (actor.Closing) continue;
                string failure = null;
                try { if (settleCraft) DrainWorldExitCraftReceipt(actor); }
                catch (Exception error) { failure = error.Message; }
                CloseActor(actor, failure);
            }
            FinishArchiveRetirement();
        }
        private void BeginArchiveRetirement()
        {
            if (archiveRetiring) return;
            // Hide current management immediately, without changing the old
            // session or body activation underneath its in-flight receipts.
            archiveRetiring=true;
            RetireChatIdentity();
            ownerTrail?.BreakSegment();
            ownerTrail=null;
            F5.CompanionCreationSession.DisposeFor(this);
            CancelItemGesture();
            EndPasswordSession();
            foreach(var actor in actors.Values)
            {
                actor.RetiringForOwner=true;
                if(actor.Closing)continue;
                RetireTaskForActor(actor,"玩家角色已切换，队友不再接收新的操作。");
                DrainCompanionInput(actor);
            }
        }
        private void FinishArchiveRetirement()
        {
            // Only publication changes. Accepted archive I/O and closing
            // activations still own the exact profile and final revision.
            profiles.SetPublicationAllowed(false);
            ownerArchiveFile=null;ownerArchivePath=null;ownerArchiveCloud=false;archiveRetiring=false;
            ownerArchivePrimary=null;ownerArchiveSocket=null;
            savingCreation=Guid.Empty;LastCreatedId=Guid.Empty;Result(true,"");
        }
        private bool OwnerArchivePrimaryCurrent() => Main.netMode==1 && ownerArchivePrimary!=null && ownerArchiveSocket!=null &&
            ReferenceEquals(Netplay.Connection,ownerArchivePrimary) && ReferenceEquals(Netplay.Connection.Socket,ownerArchiveSocket) &&
            ownerArchivePrimary.IsConnected();

        private void RememberArchivePrimary(string path)
        {
            ownerArchivePrimary=path!=null && Main.netMode==1?Netplay.Connection:null;
            ownerArchiveSocket=ownerArchivePrimary?.Socket;
        }
        internal bool ArchiveIdentityCurrent() => !Main.gameMenu && ArchiveIdentityMatchesActiveFiles();

        private bool ArchiveIdentityMatchesActiveFiles()
        {
            if (archiveRetiring || ownerArchivePath==null || owner==null ||
                !ReferenceEquals(world,Main.ActiveWorldFileData) || !ReferenceEquals(ownerArchiveFile,Main.ActivePlayerFileData) ||
                !ReferenceEquals(owner,ownerArchiveFile?.Player)) return false;
            string path=CharacterIdentity.Path(out bool cloud);
            return cloud==ownerArchiveCloud && String.Equals(path,ownerArchivePath,StringComparison.Ordinal);
        }
        private void UpdateArchiveIdentity()
        {
            if (failed || Main.gameMenu || world==null || !ReferenceEquals(world,Main.ActiveWorldFileData)) return;
            var nextFile=Main.ActivePlayerFileData;
            Player nextOwner=nextFile?.Player;
            string path=CharacterIdentity.Path(out bool cloud);
            if (!archiveRetiring && ReferenceEquals(owner,nextOwner) && ReferenceEquals(ownerArchiveFile,nextFile) &&
                String.Equals(path,ownerArchivePath,StringComparison.Ordinal) && cloud==ownerArchiveCloud)
            {
                RememberArchivePrimary(path);
                return;
            }
            if (archiveRetiring || ownerArchivePath!=null || !ReferenceEquals(owner,nextOwner))
            {
                BeginArchiveRetirement();
                bool readyToSwitch=true;
                bool retainReceipts=path!=null && OwnerArchivePrimaryCurrent();
                foreach(var actor in actors.Values.ToArray())
                {
                    if(actor.Closing)continue;
                    // Only the original endpoint can close these receipts:
                    // old actor FIFO for crafting/fish, primary for chest slots.
                    try
                    {
                        if(retainReceipts && (!DrainOwnerSwitchReceipts(actor) || TaskChestCanStillReply(actor)))readyToSwitch=false;
                        else CloseActor(actor,null);
                    }
                    catch(Exception error){CloseActor(actor,error.Message);}
                }
                if(!readyToSwitch)return;
                FinishArchiveRetirement();
                session++;BeginPasswordSession();
            }
            owner=nextOwner;ownerArchiveFile=nextFile;ownerArchivePath=path;ownerArchiveCloud=cloud;
            RememberArchivePrimary(path);
            profiles.SetPublicationAllowed(path!=null);
        }
        public void Update(ulong updateTick)
        {
            // Native bodies borrow Main.myPlayer in a bounded scope. Such a
            // callback is neither a new human owner nor a missing file identity.
            if(CompanionHooks.CurrentActor!=null)return;
            UpdateArchiveIdentity();
            F5.CompanionCreationSession.Validate(this);
            ValidateItemGesture();
            profiles.Pump();
            if (chatSettingWrites.Count!=0) PumpChatSettingWrites();
            if(savingCreation!=Guid.Empty && profiles.IsSaved(savingCreation)){savingCreation=Guid.Empty;if(Feedback=="正在保存新人物。")Feedback="";}
            PumpTaskChestReceipts();
            TrimExtractionDrops();
            foreach(var closing in actors.Values.Where(a=>a.Closing && a.CloseCaptured).ToArray())
                if(!WaitingForTaskChestActor(closing) && profiles.IsSaved(closing.Profile.Id))Release(closing,true);
            if(failed)return;
            steam.Pump();
            PumpRetiringConnections();
            PumpChat();
            PumpDukeFishing();
            if(!ArchiveIdentityCurrent())return;
            FlushItemSync();
            FlushSourceRequests();RequestSharedTerrain();
            if(actors.Count==0)
            {
                if(navigationActive){navigationWorld.Reset();navigationActive=false;}
                ownerTrail?.BreakSegment();
                ownerTrail=null;
                return;
            }
            EnsureTaskSearchFrame();
            if(navigationPlanningSession!=session || navigationPlanningStep!=Main.GameUpdateCount)
            {
                navigationPlanningStep=Main.GameUpdateCount;
                navigationPlanningSession=session;
                planningActors.Clear();
                bool observedOwner=false;
                Actor navigationActor = null;
                foreach (var a in actors.Values)
                    if (a.Ready && !a.Closing && !a.Faulted && a.Body.active && !a.Body.dead)
                    {
                        if (PlanningEligible(a)) planningActors.Add(a);
                        if (FishingFollowsOwner(a))
                        {
                            if (!observedOwner)
                            {
                                ObserveFollowOwner();
                                observedOwner=true;
                            }
                            a.Behavior.OwnerTrail=ownerTrail;
                        }
                        else a.Behavior.OwnerTrail=null;
                        var navigator = a.Behavior.Navigator;
                        // A settled bank holder bypasses Decide's route goal.
                        // Its old route must not consume another body's turn.
                        bool settledFishing = a.Fishing?.Hold == true && navigator.Supported && !navigator.TemporaryControl &&
                            !navigator.ActionCommitted;
                        if (PlanningEligible(a) && !settledFishing && navigator.NeedsPlanning(a.Body, a.Mobility))
                        {
#if DEBUG
                            a.LastNavigationRequestStep = Main.GameUpdateCount;
#endif
                            if (navigationActor == null || a.LastNavigationGrant < navigationActor.LastNavigationGrant)
                                navigationActor = a;
                        }
                    }
                if (!observedOwner && ownerTrail!=null)
                { ownerTrail.BreakSegment(); ownerTrail=null; }
                // The combat/source-refresh cadence stays separate. Every
                // body still stages its own controls before its one update.
                tacticalPlanningActor = planningActors.Count == 0 ? null : planningActors[(int)(tacticalPlanningTurn++ %
                    (uint)planningActors.Count)];
                if(navigationActor != null)
                {
                    navigationActive=true;
                    var actor=navigationActor;
                    // Eligibility can change every native step. Age belongs to
                    // the actor so entering or leaving the set cannot steal a turn.
                    actor.LastNavigationGrant = ++navigationGrant;
                    var budget=navigationBudget;
#if DEBUG
                    if(NavigationBudgetOverride!=null)budget=NavigationBudgetOverride;
#endif
                    budget.Reset();
                    try { actor.Behavior.AdvanceMovement(actor.Body,actor.Mobility,budget); }
                    catch(Exception e) { CloseActor(actor,e.Message); }
                }
                planningActors.Clear();
            }
            foreach(var a in actors.Values.ToArray())
            {
                try
                {
                    if(a.Closing)continue;
                    if(a.Faulted){CloseActor(a,a.Status);continue;}
                    if(a.Connection!=null)PumpConnection(a);
                    if(a.Closing || a.RecallAfterItemReceipt)continue;
                    if(a.DrainingActions){FinishCompanionItemDrain(a);continue;}
                    PumpTask(a);
                    if(a.AutoTeleport?.HasCandidate==true)ConsumeAutoTeleport(a);
                    UpdatePasswordAttempt(a);
                    PublishTeam(a);
                    if(a.TeamSavePending && Main.GameUpdateCount>=a.NextSave)SaveTeam(a);
                    if(a.Ready && a.Dirty && !a.TeamSavePending && !FishingStorageAwaiting(a) && !taskCrafts.ContainsKey(a) &&
                        !TaskChestPreparingArchive(a) && !profiles.SaveFailed(a.Profile.Id) && Main.GameUpdateCount>=a.NextSave)
                    {CaptureActorState(a);ItemCaptureSucceeded(a.Profile.Id);a.Dirty=false;a.NextSave=Main.GameUpdateCount+300;}
                }
                catch(Exception e){CloseActor(a,e.Message);}
            }
        }
        private CompanionOwnerTrail ObserveFollowOwner()
        {
            ownerTrail = ownerTrail ?? new CompanionOwnerTrail();
            ownerTrail.Observe(owner, Main.GameUpdateCount);
            return ownerTrail;
        }

        internal void ObserveOwnerWarp(Player player)
        {
            if (!ReferenceEquals(owner, player)) return;
            ownerTrail?.BreakSegment();
            // Fixed owner travel can be the only live consumer, so its
            // native discontinuity has an independent world-bound revision.
            if (world != null && ReferenceEquals(world,Main.ActiveWorldFileData) &&
                ReferenceEquals(player,Main.ActivePlayerFileData?.Player)) ownerWarpRevision++;
        }
        public void FailClosed(){failed=true;OnSessionEnded();}
        private void Exit(object sender,EventArgs args){DisposeChat(processExit:true);Dispose();}
        // CLR shutdown never reads native objects. Normal game-thread leaving
        // captures characters first; disposal only drains accepted bytes/locks.
        public void Dispose(){AppDomain.CurrentDomain.ProcessExit-=Exit;DisposeChat();ClearRetiringConnections();steam.Dispose();profiles.Dispose();}
        internal Actor Owned(Player p){Actor a;return p!=null && bodies.TryGetValue(p,out a) && p.whoAmI>=0 && p.whoAmI<Main.maxPlayers && ReferenceEquals(Main.player[p.whoAmI],p)?a:null;}
        internal Actor OwnedSlot(int slot){Actor a;return slots.TryGetValue(slot,out a) && ReferenceEquals(Owned(a.Body),a)?a:null;}
    }
}
