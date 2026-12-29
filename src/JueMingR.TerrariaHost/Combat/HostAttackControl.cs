using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Terraria;
using Terraria.ID;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Combat
{
    // This is the single source-attack/role owner. Sources come from a real
    // Shoot/birth or a native hand taking control of an existing body, never
    // current HeldItem alone.
    // Native lifetime, release, damage, resource use and projectile fields have
    // no write path here. Source revocation retires only our input capability.
    internal sealed partial class HostAttackControl
    {
        internal sealed class Source
        {
            internal readonly Player Player;internal readonly Item Weapon;
            internal readonly long Session;internal readonly int Slot,Type,Prefix;
#if JMR_AIM_LIGHT
            internal readonly long Selection;
#endif
            internal Source(HostCombat combat,HostCombatObservation observation,Item item)
            {
                Player=combat.Player;Weapon=item;Session=observation.Session;Slot=Player.selectedItem;Type=item.type;Prefix=item.prefix;
#if JMR_AIM_LIGHT
                Selection=combat.Tools.SelectionIntent;
#endif
            }
        }
        internal sealed class ShotReceipt
        {
            internal HostAttackControl Owner;internal Source Source;internal ShotReceipt Previous;internal CombatCursorScope Cursor;internal bool Ended;internal HostAttackPhase Phase;internal ulong BirthCutoff;
        }
        private sealed class Controlled
        {internal HostGuidedWindow GuidedWindow;internal HostPrismSteering.ViewLease PrismView;internal Projectile Shot;internal int Key,Type,SelectedLife,RequiredRange=16,PhoenixCounter;internal Source Source;internal AttackContact Contact,NextKillContact,AlternateKillContact,AlternateNextKillContact;internal HostAttackSolution Solution;internal Vector2 HeldOwnerCenter;internal float HeldScale,HeldRotation,HeldGravity;internal Vector2 KillOrigin,NextKillOrigin,Point;internal bool ChildLaterSlot,HasPoint,BornNext,ManagedYoyo,YoyoEnhanced;internal Vector2 YoyoPoint;internal AttackAmmoSnapshot Ammo;internal HostAttackObstacles Obstacles,AlternateKillObstacles;internal uint Prepared,Born;internal ulong BirthOrdinal;internal NpcIdentity Target,RangeTarget;internal HostYoyoNavigation Navigation,PreviewNavigation;internal HostGuidedNavigation Guided,PreviewGuided;internal HostBeamAttack.Child ContactChild;internal List<HostBeamAttack.Child> Children=new List<HostBeamAttack.Child>(6);}
        private readonly HostCombat combat;private readonly HostCombatObservation observation;
        private readonly Dictionary<int,Controlled> shots=new Dictionary<int,Controlled>();
        private readonly List<int> retired=new List<int>(64);
        private readonly PredictionTerrain terrain=new PredictionTerrain();
        private HostProjectileEnvironment.State environmentState;
        private ShotReceipt owner;
        private ulong birthOrdinal;
        private NpcTrajectory preparedTimeline;private HostAttackPhase preparedPhase;
        private Source opening;private AttackAmmoSnapshot openingAmmo;private Vector2 openingPoint;private uint openingStep;private bool openingUsable;
        private HostYoyoNavigation openingNavigation;private HostGuidedNavigation openingGuided;
        private Controlled presentation;
        private uint finiteHeldWorldStep;private bool hasFiniteHeldWorldStep,finiteHeldDemandRaised;
        private uint maintenanceStep;private bool hasMaintenanceStep;
        internal HostAttackControl(HostCombat combat,HostCombatObservation observation){this.combat=combat;this.observation=observation;}
        // A held hotkey can request the same slot every tick. SelectionIntent
        // tells automation to yield, but only the actual hand identifies a shot.
        // Birth identity outlives demand and configuration saves. Keeping it
        // cannot grant input: observation/preparation and execution each have
        // their own current demand/permission checks below.
        private bool Current(Source source)
        {
#if JMR_AIM_LIGHT
            if(Prediction.AimLightTrace.PrismConsuming && Prediction.AimLightTrace.PrismSourceMatches(source))return PrismCurrent(source);
#endif
            var player=combat.Player;return source!=null && player!=null && player.active && !player.dead && !player.ghost && combat.Runtime.IsSessionActive && ReferenceEquals(source.Player,player) && source.Session==observation.Session && source.Slot==player.selectedItem && ReferenceEquals(player.HeldItem,source.Weapon) && source.Weapon.type==source.Type && source.Weapon.prefix==source.Prefix;}
        private bool Observed(Source source)
        {
#if JMR_AIM_LIGHT
            if(Prediction.AimLightTrace.PrismConsuming && Prediction.AimLightTrace.PrismSourceMatches(source))return Current(source) && Prediction.AimLightTrace.Gate(Prediction.AimLightTrace.PrismGate.Demand,combat.Attack.AttackObservationDemand);
#endif
            return Current(source) && combat.Attack.AttackObservationDemand;}
        private bool Allowed(Source source)
        {
#if JMR_AIM_LIGHT
            if(Prediction.AimLightTrace.PrismConsuming && Prediction.AimLightTrace.PrismSourceMatches(source))return Observed(source) && Prediction.AimLightTrace.Gate(Prediction.AimLightTrace.PrismGate.Aim,observation.Options.Aim) && combat.AimAdmitted(combat.Player);
#endif
            return Observed(source) && observation.Options.Aim && combat.AimAdmitted(combat.Player);}
        internal bool Pending
        {get{foreach(var entry in shots.Values)if((entry.Type==444 || HostGuidedAttack.Handles(entry.Type) && HostGuidedAttack.Consumes(combat.Player,entry.Shot) || HostWhipAttack.Pending(entry.Shot) || HostFlailAttack.Handles(entry.Type) || HostDirectionalControl.Handles(entry.Type) && HostDirectionalControl.Pending(combat.Player,entry.Shot)) && Valid(entry))return true;return false;}}
        // Scheduling reads an already prepared input, never mints permission.
        // Safe navigation/held points need no damage contact or red marker.
        internal bool HasPreparedInput
        {
            get
            {
                if(!combat.Attack.Permission || !combat.Attack.CurrentReceiver || !combat.Attack.TimelineCurrent(preparedTimeline))return false;
                if(openingUsable && openingStep==Main.GameUpdateCount && opening!=null && Allowed(opening))return true;
                foreach(var entry in shots.Values)
                {
                    if(entry.Type==698)continue; // A sealed impact has observation, never a prepared input capability.
                    if(entry.ManagedYoyo && entry.YoyoEnhanced && entry.Born==Main.GameUpdateCount && Valid(entry) && entry.Ammo!=null && entry.Ammo.IdentityMatches(combat.Player,entry.Source.Weapon) && entry.Target.Equals(observation.Selection.Target) && combat.Use.ManagedYoyoHeld(entry.Shot))return true;
                    if(Valid(entry) && entry.Prepared==Main.GameUpdateCount && entry.Target.Equals(observation.Selection.Target) && (entry.HasPoint || entry.Contact!=null || entry.NextKillContact!=null))return true;
                }
                return false;
            }
        }
        internal bool HasObservedSolar
        {get{foreach(var entry in shots.Values)if(entry.Type==611 && Observed(entry))return true;return false;}}
        internal int SolarOpeningDelay
        {
            get
            {
                int delay=0;
                foreach(var entry in shots.Values)if(entry.Type==611 && Observed(entry))
                {
                    // AI75 kills at ai0=30 and still calls SetDummyItemTime(2)
                    // on that action. The following player update spends its
                    // tail; only the next update can emit a fresh arc.
                    var shot=entry.Shot;int remaining=Math.Max(0,(int)Math.Ceiling((30-shot.ai[0])/shot.MaxUpdates));
                    delay=Math.Max(delay,remaining+1);
                }
                return delay;
            }
        }
        internal bool HasObservedPulse
        {get{foreach(var entry in shots.Values)if(HostPulseAttack.Handles(entry.Type) && Observed(entry))return true;return false;}}
        private bool Valid(Controlled entry)
        {
#if JMR_AIM_LIGHT
            if(Prediction.AimLightTrace.PrismConsuming)
            {
                if(Prediction.AimLightTrace.PrismTracked(entry.Shot))return PrismValid(entry);
                // BasicPermission may query other pending roles. Their failed
                // membership is not this 633 consumer's first rejection.
                Prediction.AimLightTrace.PrismSuspend();
                try{return entry.Shot.active && entry.Shot.owner==combat.Player?.whoAmI && (int)entry.Shot.key==entry.Key && entry.Shot.type==entry.Type && Allowed(entry.Source);}
                finally{Prediction.AimLightTrace.PrismResume();}
            }
#endif
            return entry.Shot.active && entry.Shot.owner==combat.Player?.whoAmI && (int)entry.Shot.key==entry.Key && entry.Shot.type==entry.Type && Allowed(entry.Source);}
        private bool Observed(Controlled entry)
        {return entry.Shot.active && entry.Shot.owner==combat.Player?.whoAmI && (int)entry.Shot.key==entry.Key && entry.Shot.type==entry.Type && Observed(entry.Source);}
        private bool Current(Controlled entry)
        {return entry.Shot.active && entry.Shot.owner==combat.Player?.whoAmI && (int)entry.Shot.key==entry.Key && entry.Shot.type==entry.Type && Current(entry.Source);}
        private static bool RetainedConsumer(Projectile shot)
        {return HostGuidedAttack.Handles(shot.type) || HostDirectionalControl.Handles(shot.type) || HostHeldAttack.Handles(shot.type) || HostYoyoNavigation.Handles(shot) || shot.type==444 || shot.type==1035;}
        private bool RetainedWeapon(Item item)
        {return HostGuidedAttack.Handles(item.shoot) || HostDirectionalControl.Weapon(combat.Player,item) || HostHeldAttack.Weapon(item.type) || HostYoyoNavigation.Weapon(item) || item.shoot==444 || HostWhipAttack.Weapon(item);}
        private static void EnsureNavigation(Controlled entry)
        {if(entry.Navigation==null && HostYoyoNavigation.Handles(entry.Shot))entry.Navigation=new HostYoyoNavigation();if(entry.Guided==null && HostGuidedAttack.Handles(entry.Type))entry.Guided=new HostGuidedNavigation();}
        // Once per world step, inspect only registered births. Direct native
        // deactivation has no Kill callback; it still cannot accumulate stale
        // sources. No projectile-pool discovery or prediction runs while OFF.
        internal void PollSources()
        {
            if(foxsparksHand.Body!=null && !FoxsparksHandCurrent())foxsparksHand=default(FoxsparksHand);
            if(shots.Count==0 || hasMaintenanceStep && maintenanceStep==Main.GameUpdateCount)return;
            hasMaintenanceStep=true;maintenanceStep=Main.GameUpdateCount;retired.Clear();
            foreach(var pair in shots)if(!Current(pair.Value) || !combat.Attack.AttackObservationDemand && !RetainedConsumer(pair.Value.Shot))retired.Add(pair.Key);
            foreach(int key in retired)shots.Remove(key);
        }
        // Kill can reuse the same pool object before returning. Its receipt's
        // original full key must never retire that object's new generation.
        internal void Retired(Projectile shot,int key)
        {
            if(ReferenceEquals(foxsparksHand.Body,shot) && foxsparksHand.Key==key)foxsparksHand=default(FoxsparksHand);
            Controlled entry;if(shots.TryGetValue(key,out entry) && ReferenceEquals(entry.Shot,shot))shots.Remove(key);
        }
        private static bool FiniteHeld(int type){return type==615 || type==630 || type==705;}
        internal bool HasFiniteHeldSources
        {get{foreach(var entry in shots.Values)if(FiniteHeld(entry.Type) && Valid(entry))return true;return false;}}
        internal bool FiniteHeldActionNeeded
        {
            get
            {
                var player=combat.Player;
                if(player==null || !FiniteHeld(player.HeldItem.shoot))return true;
                // Source demand follows the same native mouse-read window as
                // the post-NPC consumer. AI075's normal extraUpdates=0 bodies
                // decrement ai1 before that read and refresh dummy hand timers
                // to 2. Their intervening cooldowns need no action publication.
                // A real new hand, absent/invalid registration, or an unusual
                // update count keeps the original conservative demand. Multiple
                // registered bodies are ORed; one cooling body cannot hide a
                // ready sibling. This never retires range progress or gates the
                // independent Path, clear-line or read-only future readers.
                if(HostAttackWindow.Opening(combat,player,player.HeldItem))return true;
                bool registered=false;
                foreach(var entry in shots.Values)
                {
                    if(!FiniteHeld(entry.Type) || !Valid(entry))continue;
                    registered=true;
                    if(entry.Shot.extraUpdates!=0 || HostHeldAttack.Consumes(player,entry.Shot))return true;
                }
                return !registered;
            }
        }
        internal int RequiredFiniteHeldRange(NpcIdentity target)
        {int required=16;foreach(var entry in shots.Values)if(FiniteHeld(entry.Type) && Valid(entry) && entry.RangeTarget.Equals(target))required=Math.Max(required,entry.RequiredRange);return required;}
        internal void ReleaseFiniteHeldDemand()
        {
            // Only the actual permission/channel edge retires desired future
            // coverage. Routine phase Clear/Retire and native shot cooldowns
            // must preserve a short-prefix continuation for its next epoch.
            if(!finiteHeldDemandRaised)return;finiteHeldDemandRaised=false;
            foreach(var entry in shots.Values)if(FiniteHeld(entry.Type)){entry.RequiredRange=16;entry.RangeTarget=default(NpcIdentity);}
        }
        internal void PrepareProjectileWorld(NpcTrajectory timeline)
        {
            if(hasFiniteHeldWorldStep && finiteHeldWorldStep==Main.GameUpdateCount)return;
            hasFiniteHeldWorldStep=true;finiteHeldWorldStep=Main.GameUpdateCount;
            // Withdraw this world's old phase before budget denial. No AI may
            // recover a BeforeNpc chase/receiver snapshot after NPC movement.
            foreach(var entry in shots.Values)if(FiniteHeld(entry.Type))Retire(entry);
            if(timeline==null || !timeline.Identity.Equals(observation.Selection.Target) || !combat.Attack.TimelineCurrent(timeline) || !ProjectileTimelineCurrent(timeline))return;
            preparedTimeline=timeline;preparedPhase=HostAttackPhase.Projectiles;
            foreach(var entry in shots.Values)
            {
                // AI075 decrements ai[1] before its firing gate and only then
                // reads the mouse. Cooldown worlds cannot consume this plan;
                // a read-only future-hand preview remains a separate reader.
                // Keep retirement above so no old input survives a skipped gate.
                if(!FiniteHeld(entry.Type) || !Valid(entry) || !HostHeldAttack.Consumes(combat.Player,entry.Shot) || !CombatPredictionWork.TryContinue())continue;
                if(!entry.RangeTarget.Equals(timeline.Identity)){entry.RangeTarget=timeline.Identity;entry.RequiredRange=16;}
                try{SolveEntry(entry,timeline,HostAttackPhase.Projectiles,terrain,combat.Player,beforeProjectilePass:true);}
                finally
                {
                    // A missing full Contact is normal for this input model.
                    // Schedule its observed arrival, never double the NPC tail
                    // merely because the old family proof was not produced.
                    if(entry.Solution.ReceiveTick>=0)
                        entry.RequiredRange=Math.Max(16,Math.Min(NpcPredictionCache.Horizon,entry.Solution.ReceiveTick+8));
                    finiteHeldDemandRaised|=entry.RequiredRange>16;
                }
            }
        }
        private static bool ProjectileTimelineCurrent(NpcTrajectory timeline)
        {
            int tick=(int)((long)Main.GameUpdateCount-timeline.SampleTick);
            if(tick<0 || tick>=timeline.Count || !CombatSelection.Valid(timeline.Identity,timeline.Identity.Session))return false;
            var n=Main.npc[timeline.Identity.Slot];var point=timeline[tick];var b=point.Bounds;
            // The published owner body stores position+netOffset as Single.
            // Subtracting its rounded coordinate cannot recover netOffset at
            // large positions. Match the same stored body instead; raw motion
            // and all other phase premises remain independently exact.
            Vector2 ownerBody=n.position+n.netOffset;var publishedOwner=point.OwnerBounds;
            return n.position.X==b.X && n.position.Y==b.Y && n.width==b.Width && n.height==b.Height &&
                ownerBody.X==publishedOwner.X && ownerBody.Y==publishedOwner.Y && n.velocity.X==point.Vx && n.velocity.Y==point.Vy &&
                n.ai[0]==point.Phase && n.wet==point.Wet && n.noTileCollide==point.NoTileCollide && n.reflectsProjectiles==point.ReflectsProjectiles;
        }
        internal ShotReceipt BeginShot(Player player,Item item,CombatCursorScope cursor)
        {
            var receipt=new ShotReceipt{Owner=this,Cursor=cursor,Previous=owner,Phase=preparedPhase,BirthCutoff=birthOrdinal};owner=receipt;
            if(ReferenceEquals(player,combat.Player) && item!=null && !item.IsAir && (combat.Attack.AttackObservationDemand || RetainedWeapon(item)))
            {var source=new Source(combat,observation,item);if(Current(source))receipt.Source=source;}
            return receipt;
        }
        internal ShotReceipt BeginDamage(Projectile shot)
        {
            Controlled entry;if(!shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot) || !HostYoyoNavigation.Handles(shot) || !Current(entry) || shot.ai[0]<0)return null;
            // Only a naturally executing registered ball Damage can lend its
            // source to a glove's real second-ball birth. Matching type/owner
            // in an arbitrary current array is not causal authorization.
            var receipt=new ShotReceipt{Owner=this,Source=entry.Source,Previous=owner,Phase=HostAttackPhase.Projectiles,BirthCutoff=birthOrdinal};owner=receipt;return receipt;
        }
        internal ShotReceipt BeginDerived(Projectile shot)
        {
            Controlled entry;if(!shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot) || !Observed(entry) || (shot.type==439?!HostLaserAttack.Consumes(combat.Player,shot):shot.type!=697))return null;
            // Only an observed parent's real AI call lends its source to
            // sealed pulses. This receipt carries identity, never input.
            var receipt=new ShotReceipt{Owner=this,Source=entry.Source,Previous=owner,Phase=HostAttackPhase.Projectiles,BirthCutoff=birthOrdinal};owner=receipt;return receipt;
        }
        internal void EndShot(ShotReceipt receipt)
        {
            if(receipt==null || receipt.Ended)return;receipt.Ended=true;receipt.Cursor?.End();
            while(owner!=null && owner.Ended)owner=owner.Previous;
            // Newly born controllers can get their first AI in the SAME native
            // projectile pass. Reuse the already captured shared future at the
            // real birth boundary; never recapture/select inside each AI call.
            if(combat.Attack.OriginalAttackPredictionAllowed && receipt.Source!=null && preparedTimeline!=null && birthOrdinal>receipt.BirthCutoff)
            {
                try{using(observation.PredictionWork.Enter(Main.GameUpdateCount)){PrepareBorn(receipt.Source,receipt.Phase,receipt.BirthCutoff);}}
                catch(CombatPredictionBudgetExceededException){Clear();}
                catch(Exception error){combat.Attack.FailLocal(error);}
            }
        }
        internal void Created(Player player,Projectile shot)
        {
            if(shot.type==632 || shot.type==461)
            {
                Controlled parent;int key=(int)(Terraria.DataStructures.ProjectileKey)shot.ai[1];
                if(shots.TryGetValue(key,out parent) && Current(parent) && parent.Children.Count<6 && (shot.type==632 && parent.Type==633 || shot.type==461 && parent.Type==460))parent.Children.Add(new HostBeamAttack.Child(shot));
                return;
            }
            // Continuous pulses can outlive many later firing windows. The
            // native pool bounds this identity registry; sealed roles never
            // enter execution preparation or acquire an input capability.
            if(owner?.Source==null || !ReferenceEquals(player,combat.Player) || !Current(owner.Source) || !combat.Attack.AttackObservationDemand && !RetainedConsumer(shot) || shots.Count>=Main.maxProjectiles)return;
            if(shot.type==1035 && !HostWhipAttack.Primary(shot))return;
            if(!HostGuidedAttack.Handles(shot.type) && !HostDirectionalControl.Handles(shot.type) && shot.type!=698 && shot.type!=444 && shot.type!=1035 && shot.type!=611 && !HostPulseAttack.Handles(shot.type) && !HostHarpoonAttack.Handles(shot.type) && !HostHeldAttack.Handles(shot.type) && !HostYoyoNavigation.Handles(shot))return;
            if(HostYoyoNavigation.Handles(shot) && shot.ai[0]<0)return;
            bool managedYoyo=HostYoyoNavigation.Handles(shot) && combat.Use.ManagedYoyoHeld(shot);
            // Only the managed birth borrows the opening's ammo receipt. Other
            // controllers keep their existing independently prepared members;
            // a previous opening must not supply a later unrelated source.
            shots[(int)shot.key]=new Controlled{Shot=shot,Key=(int)shot.key,Type=shot.type,Source=owner.Source,BirthOrdinal=++birthOrdinal,Born=Main.GameUpdateCount,BornNext=Main.ProjectileUpdateLoopIndex>=0 && shot.whoAmI<=Main.ProjectileUpdateLoopIndex,ManagedYoyo=managedYoyo,YoyoPoint=openingPoint,YoyoEnhanced=openingUsable,Ammo=managedYoyo?openingAmmo:null,Navigation=combat.Attack.AttackObservationDemand && HostYoyoNavigation.Handles(shot)?new HostYoyoNavigation():null};
        }
        internal void Clear(){PreviewGuidedWindow=default(HostGuidedWindow);PreviewFutureUnknown=PreviewFutureComplete=false;presentation=null;preparedTimeline=null;opening=null;openingNavigation=null;openingGuided=null;openingUsable=false;foreach(var entry in shots.Values)Retire(entry);}
        // An individual natural consumer can revoke only its own prepared
        // capability. Source lifetime belongs to birth/retirement/session; an
        // unrelated or repeated projectile callback must never walk that pool.
        private static void Retire(Controlled entry)
        {entry.GuidedWindow=default(HostGuidedWindow);entry.Contact=entry.NextKillContact=entry.AlternateKillContact=entry.AlternateNextKillContact=null;entry.Solution=default(HostAttackSolution);entry.HasPoint=false;entry.ContactChild=null;entry.Obstacles=entry.AlternateKillObstacles=null;}
        // Execution retirement alone leaves a read-only fact intact. Only an
        // actual consumer's failed dependency check revokes its bound fact;
        // no other source is searched and Draw never checks terrain here.
        private void RejectDependencies(Controlled entry)
        {Retire(entry);if(ReferenceEquals(previewSource,entry))ClearPreview();}
        internal void ResetPreparation(){Clear();ClearPreview();foreach(var entry in shots.Values)entry.YoyoEnhanced=false;preparedTimeline=null;opening=null;hasFiniteHeldWorldStep=finiteHeldDemandRaised=false;}
        internal void Reset(){ResetPreparation();shots.Clear();foxsparksHand=default(FoxsparksHand);birthOrdinal=0;hasMaintenanceStep=false;}
        internal void Prepare(NpcTrajectory timeline,HostAttackPhase phase)
        {
            Clear();retired.Clear();terrain.Reset();environmentState=new HostProjectileEnvironment.State(true);preparedTimeline=timeline;preparedPhase=phase;
            opening=null;
            // Native AI99 primary/paired control refreshes dummy timers to 2;
            // those actions cannot emit from the hand. Detached magic-string
            // balls do not own that timing. Gate only new yoyo openings, never
            // the shared demand, live-entry preparation or 1035's later windows.
            if(timeline!=null && (HostHeldAttack.Weapon(combat.Player.HeldItem.type) || HostDirectionalControl.Weapon(combat.Player,combat.Player.HeldItem) && HostAttackWindow.Opening(combat,combat.Player,combat.Player.HeldItem) || HostYoyoNavigation.Weapon(combat.Player.HeldItem) && HostAttackWindow.Opening(combat,combat.Player,combat.Player.HeldItem) || HostGuidedAttack.Weapon(combat.Player.HeldItem) && GuidedOpening(combat.Player,combat.Player.HeldItem) || HostWhipAttack.Weapon(combat.Player.HeldItem)))
            {
                opening=new Source(combat,observation,combat.Player.HeldItem);openingAmmo=AttackAmmoSnapshot.Capture(combat.Player,opening.Weapon);openingStep=Main.GameUpdateCount;
                if(openingAmmo!=null)
                {if(HostGuidedAttack.Weapon(opening.Weapon)){AttackContact contact;HostGuidedNavigation.OpeningShot(combat.Player,opening.Weapon,openingAmmo,timeline,new HostAttackClock(timeline,phase),HostAttackPlayerFrame.Capture(combat.Player,timeline),out openingPoint,out openingUsable,out openingGuided,out contact);}else if(HostYoyoNavigation.Weapon(opening.Weapon)){if(combat.Use.ManagedAttackIntent(combat.Player) && combat.Player.magicString)openingUsable=HostYoyoReleaseAttack.TryPoint(combat.Player,opening.Weapon,openingAmmo.Speed,timeline,new HostAttackClock(timeline,phase),terrain,out openingPoint);else openingUsable=HostYoyoNavigation.OpeningPoint(combat.Player,opening.Weapon,timeline,out openingPoint,out openingNavigation);}else if(HostDirectionalControl.Weapon(combat.Player,opening.Weapon))openingUsable=HostDirectionalControl.OpeningPoint(timeline,new HostAttackClock(timeline,phase),out openingPoint);else if(HostWhipAttack.Weapon(opening.Weapon))openingUsable=HostWhipAttack.TryPoint(combat.Player,null,timeline,new HostAttackClock(timeline,phase),terrain,out openingPoint);else{openingPoint=HostHeldAttack.OpeningPoint(combat.Player,opening.Weapon,openingAmmo,timeline);openingUsable=true;}}
            }
            HostYoyoNavigation.GroupFacts yoyoGroup=null;
            foreach(var pair in shots)
            {
                var entry=pair.Value;if(!Observed(entry)){retired.Add(pair.Key);continue;}if(!Valid(entry) || HostPulseAttack.Handles(entry.Type) || HostHarpoonAttack.Handles(entry.Type))continue;
                EnsureNavigation(entry);
                if(timeline==null || !timeline.Identity.Equals(observation.Selection.Target))continue;
                if(entry.Navigation!=null && !entry.ManagedYoyo && yoyoGroup==null)yoyoGroup=new HostYoyoNavigation.GroupFacts(combat.Player);
                PrepareEntry(entry,timeline,phase,yoyoGroup);
            }
            foreach(int key in retired)shots.Remove(key);
        }
        private bool GuidedOpening(Player player,Item item)
        {
            if(!HostAttackWindow.Opening(combat,player,item))return false;
            // A live native controller owns this channel. Do not spend a
            // second hand search on an opening which cannot actually happen.
            foreach(var entry in shots.Values)if(Current(entry) && entry.Type==item.shoot)return false;
            return !OpeningBlocked(player,item.shoot);
        }
        // A reused parent source is causal authority, not a request to replay
        // that parent between its AI and Movement/Damage. Only births inside
        // this receipt receive same-pass preparation; siblings keep their phase.
        private void PrepareBorn(Source source,HostAttackPhase phase,ulong cutoff)
        {
            HostYoyoNavigation.GroupFacts yoyoGroup=null;
            foreach(var entry in shots.Values)if(entry.BirthOrdinal>cutoff && ReferenceEquals(entry.Source,source) && Valid(entry) && !HostPulseAttack.Handles(entry.Type) && !HostHarpoonAttack.Handles(entry.Type))
            {EnsureNavigation(entry);if(entry.Navigation!=null && !entry.ManagedYoyo && yoyoGroup==null)yoyoGroup=new HostYoyoNavigation.GroupFacts(combat.Player);PrepareEntry(entry,preparedTimeline,phase,yoyoGroup);}
        }
        private void PrepareEntry(Controlled entry,NpcTrajectory timeline,HostAttackPhase phase,HostYoyoNavigation.GroupFacts yoyoGroup)
        {
            // Actual finite-held input has one owner: the post-NPC world pass.
            // A CompletedWorld replay cannot be consumed on the next GUC and
            // is retired by that pass anyway. Read-only Preview uses its own
            // private view and calls SolveEntry directly, including future delay.
            if(FiniteHeld(entry.Type))
            {Retire(entry);if(phase==HostAttackPhase.Projectiles && HostHeldAttack.Consumes(combat.Player,entry.Shot))SolveEntry(entry,timeline,phase,terrain,combat.Player);return;}
            if(entry.ManagedYoyo && !combat.Use.ManagedAttackIntent(combat.Player))entry.ManagedYoyo=false;if(entry.ManagedYoyo){entry.Prepared=Main.GameUpdateCount;entry.Target=timeline.Identity;return;}SolveEntry(entry,timeline,phase,terrain,combat.Player,yoyoGroup:yoyoGroup);
        }
        private static void SolveEntry(Controlled entry,NpcTrajectory timeline,HostAttackPhase phase,PredictionTerrain terrain,Player player,int delay=0,HostAttackPlayerFrame? preparedPlayer=null,HostYoyoNavigation.GroupFacts yoyoGroup=null,bool beforeProjectilePass=false,HostPrismSteering.Camera? prismCamera=null)
        {
            // PreviewGuided is reusable storage, not this invocation's fact.
            // Age rejection and an autonomous returning knife must both leave
            // progress unknown even if the previous private solve completed.
            entry.GuidedWindow=default(HostGuidedWindow);var requestedPhase=phase;
            if(entry.BornNext && entry.Born==Main.GameUpdateCount && phase==HostAttackPhase.Projectiles)phase=HostAttackPhase.CompletedWorld;
            var clock=new HostAttackClock(timeline,phase,delay,beforeProjectilePass);int age=clock.Age;if(age<0 || age>1+delay || clock.FirstTick>=timeline.Count)return;
            var playerFrame=preparedPlayer??(entry.Navigation!=null || HostGuidedAttack.Handles(entry.Type) || HostHeldAttack.Handles(entry.Type) || HostDirectionalBladeAttack.Handles(entry.Type) || HostDirectionalStaffAttack.Handles(entry.Type)?HostAttackPlayerFrame.Capture(player,timeline):default(HostAttackPlayerFrame));
            if(HostPulseAttack.Handles(entry.Type))entry.Contact=HostPulseAttack.Known(player,entry.Shot,timeline,clock,terrain,out entry.Obstacles);
            if(HostHarpoonAttack.Handles(entry.Type))entry.Contact=HostHarpoonAttack.Known(player,entry.Shot,timeline,clock,terrain,out entry.Obstacles);
            if(entry.Type==1035){entry.HasPoint=HostWhipAttack.Pending(entry.Shot) && HostWhipAttack.TryPoint(player,entry.Shot,timeline,clock,terrain,out entry.Point);entry.Contact=null;}
            if(HostDirectionalControl.Handles(entry.Type)){entry.HasPoint=HostDirectionalControl.TryPoint(player,entry.Shot,timeline,clock,out entry.Point);entry.Contact=null;}
            if(entry.Source==null && (HostDirectionalControl.Handles(entry.Type) || entry.Type==698))entry.Shot.damage=player.GetWeaponDamage(player.HeldItem);
            if(HostDirectionalBladeAttack.Handles(entry.Type) && entry.HasPoint)entry.Contact=HostDirectionalBladeAttack.Solve(player,entry.Shot,timeline,clock,terrain,playerFrame,entry.Point,out entry.Obstacles);
            if(HostDirectionalStaffAttack.Handles(entry.Type))
            {if(!entry.HasPoint)HostDirectionalControl.OpeningPoint(timeline,clock,out entry.Point);entry.Contact=HostDirectionalStaffAttack.Solve(player,entry.Shot,timeline,clock,terrain,playerFrame,entry.Point,out entry.Obstacles);}
            if(entry.Type==1117)
            {if(!entry.HasPoint)HostDirectionalControl.OpeningPoint(timeline,clock,out entry.Point);entry.Contact=HostDirectionalStormAttack.Solve(player,entry.Shot,timeline,clock,terrain,entry.Point,out entry.Obstacles,entry.Source==null,player.HeldItem.shootSpeed);}
            if(entry.Navigation!=null)
            {
                entry.Contact=entry.Navigation.PrepareWithPlayer(player,entry.Shot,timeline,clock,out entry.Point,out entry.HasPoint,playerFrame,yoyoGroup);
                entry.Obstacles=entry.Navigation.Obstacles;
            }
            if(HostGuidedAttack.Handles(entry.Type))
            {
                if(HostGuidedAttack.Consumes(player,entry.Shot))
                {
                    if(entry.Guided==null)entry.Guided=new HostGuidedNavigation();
                    entry.Contact=entry.Guided.Prepare(player,entry.Shot,timeline,clock,playerFrame,out entry.Point,out entry.HasPoint);
                    entry.GuidedWindow=entry.Guided.Window.AtPhase(requestedPhase);
                }
                else if(entry.Type==491)entry.Contact=HostFlyingKnifeAttack.SolvePrepared(player,entry.Shot,timeline,clock,terrain,playerFrame);
            }
            if(HostHeldAttack.Handles(entry.Type) && (player.channel || HostFlailAttack.Handles(entry.Type)))
            {
                if(FiniteHeld(entry.Type))
                {
                    entry.Ammo=AttackAmmoSnapshot.CaptureController(player,player.HeldItem,entry.Type==705?12:14);
                    entry.Solution=HostHeldAttack.PrepareRepresentative(player,entry.Shot,entry.Ammo,timeline,clock,terrain,playerFrame);
                    entry.Contact=entry.Solution.Contact;entry.Point=entry.Solution.Point;entry.HasPoint=entry.Solution.HasPoint;entry.Obstacles=null;entry.PhoenixCounter=player.phantomPhoneixCounter;
                    entry.HeldOwnerCenter=player.RotatedRelativePoint(player.MountedCenter);entry.HeldScale=entry.Shot.scale;entry.HeldRotation=player.fullRotation;entry.HeldGravity=player.gravDir;
                }
                else {entry.Contact=HostHeldAttack.SolvePrepared(player,entry.Shot,timeline,clock,terrain,out entry.Point,out entry.Ammo,out entry.Obstacles,playerFrame);entry.HasPoint=!HostFlailAttack.Handles(entry.Type) || player.channel || entry.Contact!=null;}
                if(entry.Type==633 || entry.Type==460)entry.Contact=HostBeamAttack.SolvePrepared(player,entry.Shot,entry.Children,entry.Point,timeline,clock,terrain,out entry.ContactChild,playerFrame,out entry.PrismView,prismCamera);
            }
            if(entry.Type==444)
            {
                AttackMotion motion;if(HostAttackModels.TryResolved((int)entry.Shot.localAI[0],entry.Shot.localAI[1],entry.Source?.Type??player.HeldItem.type,out motion))
                {
                    // A full pool uses oldest replacement (possibly this
                    // still-active parent), and debug random slots have no
                    // deterministic phase. Neither is an early-slot receipt.
                    bool later;if(!TryChildLaterSlot(entry.Shot,out later))return;
                    entry.ChildLaterSlot=later;entry.KillOrigin=entry.Shot.Center;
                    Projectile sample;
                    if(!ContentSamples.ProjectilesByType.TryGetValue((int)entry.Shot.localAI[0],out sample))return;
                    if(player.magicQuiver && sample.arrow && sample.extraUpdates<1)motion=motion.WithUpdates(2,1);
                    bool expiry=false;
                    if(entry.Shot.timeLeft<=entry.Shot.extraUpdates+1)
                    {
                        Vector2 center=entry.Shot.Center,velocity=entry.Shot.velocity;float sealedAngle=entry.Shot.ai[0];bool clear=true;
                        // AI78 steers back toward its sealed launch angle on
                        // every subupdate before damping and movement. Natural
                        // expiry consumes the resulting Center, not a straight
                        // .96 extrapolation of its random birth velocity.
                        for(int step=0;step<entry.Shot.timeLeft;step++)
                        {
                            if(!HostBubbleAttack.Advance(entry.Shot,terrain,ref center,ref velocity,ref sealedAngle)){clear=false;break;}
                        }
                        entry.NextKillOrigin=center;
                        expiry=clear;
                    }
                    PrepareBubbleOrder(entry,player,sample,motion,timeline,clock,terrain,later,expiry,out entry.Contact,out entry.NextKillContact,out entry.Obstacles);
                    // A preceding native sibling may free an earlier slot in
                    // this same pass. Prepare both finite receive schedules;
                    // Kill only chooses the actual order, never solves again.
                    if(later?entry.Shot.whoAmI>0:entry.Shot.whoAmI<Main.maxProjectiles-1)
                        PrepareBubbleOrder(entry,player,sample,motion,timeline,clock,terrain,!later,expiry,out entry.AlternateKillContact,out entry.AlternateNextKillContact,out entry.AlternateKillObstacles);
                }
            }
            entry.Prepared=Main.GameUpdateCount;entry.Target=timeline.Identity;
            if(FiniteHeld(entry.Type))entry.SelectedLife=Main.npc[timeline.Identity.Slot].life;
        }
        private static void PrepareBubbleOrder(Controlled entry,Player player,Projectile sample,AttackMotion motion,NpcTrajectory timeline,HostAttackClock clock,PredictionTerrain terrain,bool later,bool expiry,out AttackContact current,out AttackContact next,out HostAttackObstacles obstacles)
        {
            // Kill runs after NPCs. A lower-slot child first updates next
            // world tick, so its target sample and immunity clock both shift.
            int childAge=clock.Age+(later?0:1);
            var receive=HostAttackReceive.Capture(player,sample,timeline.Identity.Slot,clock.BeforeNpc,clock.NextWorld || !later);
            var lease=new HostAttackObstacles(player,sample,timeline,0,clock.BeforeNpc,clock.NextWorld || !later);obstacles=lease;
            AttackPassage passage=(x,y,nx,ny,w,h)=>HostProjectileEnvironment.Dry(sample,terrain,x,y,nx-x) && terrain.ProjectilePassage(x,y,nx,ny,(int)w,(int)h);
            Func<Vector2,AttackContact> solve=origin=>AttackIntercept.Solve(origin.X,origin.Y,motion,timeline,childAge,0,passage,clock.FirstTick-clock.Age,receive.Allows,(k,t,x,y)=>lease.PassOuter(k,t,motion.OuterAtSubupdate(k),x,y),(k,t,x,y)=>motion.SubupdateInOuter(k)!=0 || later && motion.OuterAtSubupdate(k)==1 || lease.BeforeNpc(t,motion.OuterAtSubupdate(k),x,y));
            current=solve(entry.KillOrigin);next=expiry?solve(entry.NextKillOrigin):null;
        }
        private bool Passage(float x,float y,float nx,float ny,float width,float height){return terrain.ProjectilePassage(x,y,nx,ny,(int)width,(int)height);}
        internal CombatCursorScope BeginOpening(Player player,Item item)
        {
            var enhanced=BeginEnhancedOpening(player,item);
            if(enhanced!=null)return enhanced;
            HostAttackInput input;
            return combat.Attack.TryBasicInput(player,item,null,HostAttackPhase.BeforeNpc,out input)?input.Begin():null;
        }
        private CombatCursorScope BeginEnhancedOpening(Player player,Item item)
        {
            if(!openingUsable || opening==null)return null;
            if(!combat.Attack.CurrentReceiver){openingUsable=false;return null;}
            if(!environmentState.Current || !terrain.Unchanged || !openingUsable || opening==null || openingNavigation!=null && !openingNavigation.Current(player) || openingGuided!=null && !openingGuided.Current(player) || !combat.Attack.Permission || !ReferenceEquals(player,opening.Player) || !ReferenceEquals(item,opening.Weapon) || !Allowed(opening) || openingStep!=Main.GameUpdateCount || openingAmmo==null || !openingAmmo.IdentityMatches(player,item) || !combat.Attack.TimelineCurrent(preparedTimeline) || !preparedTimeline.Identity.Equals(observation.Selection.Target))return null;
            var scope=CombatCursorScope.Begin(openingPoint);if(scope!=null)combat.Attack.RecordControlInput(openingPoint,null,HostAttackInputKind.Enhanced);return scope;
        }
        private static bool TryChildLaterSlot(Projectile parent,out bool later)
        {later=false;if(Terraria.Testing.DebugOptions.Shared_RandomizeProjectileSlots)return false;for(int i=0;i<Main.maxProjectiles;i++)if(!Main.projectile[i].active){later=i>parent.whoAmI;return true;}return false;}
        internal CombatCursorScope BeginKill(Projectile shot)
        {
            Controlled entry;
            if(shot.type!=444 || !shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot) || !Valid(entry) || !combat.Attack.BasicPermission || !combat.Attack.CurrentReceiver)return null;
            var enhanced=BeginEnhancedKill(shot);
            if(enhanced!=null)return enhanced;
            // Native bubble Kill still reads a fresh direction even when no
            // child receive/slot schedule could be proved. Its real source
            // and native death receipt authorize only this one consumer.
            HostAttackInput input;
            return combat.Attack.TryBasicInput(combat.Player,entry.Source.Weapon,shot,HostAttackPhase.Projectiles,out input)?input.Begin():null;
        }
        private CombatCursorScope BeginEnhancedKill(Projectile shot)
        {
            if(!combat.Attack.OriginalAttackPredictionAllowed)return null;
            Controlled entry;if(shot.type!=444 || !shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot))return null;
            if(!combat.Attack.CurrentReceiver){Retire(entry);return null;}
            bool later;
            if(!Valid(entry) || Main.GameUpdateCount<entry.Prepared || Main.GameUpdateCount-entry.Prepared>1 || !entry.Target.Equals(observation.Selection.Target))
            {Retire(entry);return null;}
            if(!environmentState.Current || !terrain.Unchanged){RejectDependencies(entry);return null;}
            if(!TryChildLaterSlot(shot,out later)){Retire(entry);return null;}
            bool alternate=later!=entry.ChildLaterSlot;var lease=alternate?entry.AlternateKillObstacles:entry.Obstacles;
            if(lease==null){Retire(entry);return null;}
            if(!lease.Unchanged){RejectDependencies(entry);return null;}
            var result=Vector2.DistanceSquared(shot.Center,entry.KillOrigin)<.01f?(alternate?entry.AlternateKillContact:entry.Contact):Vector2.DistanceSquared(shot.Center,entry.NextKillOrigin)<.01f?(alternate?entry.AlternateNextKillContact:entry.NextKillContact):null;
            Retire(entry);
            if(result==null || !combat.Attack.TimelineCurrent(result.Timeline))return null;
            return combat.Attack.ContactInput(result,entry.Source.Weapon,shot,HostAttackPhase.Projectiles).Begin();
        }
        internal AttackContact ExpectedImpact
        {
            get
            {
                if(!combat.Attack.OriginalAttackPredictionAllowed)return null;
                if(!combat.Attack.CurrentReceiver){Clear();return null;}
                if(shots.Count==0)return null;
                if(!environmentState.Current || !terrain.Unchanged)return null;
                foreach(var entry in shots.Values)
                {
                    var result=entry.Type==444?entry.NextKillContact:entry.Contact;
                    if(entry.Type==633 && !entry.PrismView.Current)continue;
                    if(!Valid(entry) || entry.Obstacles!=null && !(FiniteHeld(entry.Type)?entry.Obstacles.HeldControllerUnchanged:entry.Obstacles.Unchanged) || entry.Prepared!=Main.GameUpdateCount || result==null || !entry.Target.Equals(observation.Selection.Target) || !combat.Attack.TimelineCurrent(result.Timeline))continue;
                    if(HostGuidedAttack.Handles(entry.Type) && (!HostGuidedAttack.Consumes(combat.Player,entry.Shot) || entry.Guided==null || !entry.Guided.Current(combat.Player)))continue;
                    if(HostHeldAttack.Handles(entry.Type) && !HostFlailAttack.Handles(entry.Type) && !combat.Player.channel)continue;
                    if(entry.Navigation!=null && (!combat.Player.channel || entry.Shot.ai[0]<0 || !entry.Navigation.Current(combat.Player))){entry.Contact=null;entry.HasPoint=false;continue;}
                    if(entry.ContactChild!=null && !entry.ContactChild.Valid(entry.Shot))continue;
                    return result;
                }
                return null;
            }
        }
        internal void BindPresentation(AttackContact result)
        {presentation=null;if(result!=null)foreach(var entry in shots.Values)if(ReferenceEquals(result,entry.Type==444?entry.NextKillContact:entry.Contact)){presentation=entry;break;}}
        internal bool PresentationCurrent(AttackContact result)
        {
            if(!combat.Attack.OriginalAttackPredictionAllowed || !combat.Attack.CurrentReceiver)return false;
            // The entry reference was bound once at Capture. No registry lookup,
            // projectile pool, terrain or candidate-set scan is allowed in Draw.
            var entry=presentation;
            if(entry?.Type==633 && !entry.PrismView.Current)return false;
            if(entry==null || !environmentState.Current || !Valid(entry) || entry.Prepared!=Main.GameUpdateCount || !ReferenceEquals(result,entry.Type==444?entry.NextKillContact:entry.Contact) || !entry.Target.Equals(observation.Selection.Target) || entry.Ammo!=null && !entry.Ammo.MembersMatch(combat.Player,combat.Player.HeldItem) || entry.Obstacles!=null && !entry.Obstacles.BirthInputsCurrent)return false;
            if(HostGuidedAttack.Handles(entry.Type) && (!HostGuidedAttack.Consumes(combat.Player,entry.Shot) || entry.Guided==null || !entry.Guided.PresentationCurrent(combat.Player)))return false;
            if(HostHeldAttack.Handles(entry.Type) && !HostFlailAttack.Handles(entry.Type) && !combat.Player.channel)return false;
            if(entry.Navigation!=null && (!combat.Player.channel || entry.Shot.ai[0]<0 || !entry.Navigation.PresentationCurrent(combat.Player)))return false;
            return entry.ContactChild==null || entry.ContactChild.Valid(entry.Shot);
        }
        internal CombatCursorScope BeginAI(Projectile shot)
        {
            if(shot.type==ProjectileID.PalworldMinionFoxsparks || shot.type==ProjectileID.PalworldMinionTrustyFoxsparks)
                return BeginFoxsparksAI(shot);
            Vector2 point;return TryPoint(shot,out point)?CombatCursorScope.Begin(point):null;
        }
        // G11A can read this same prepared capability before entering its
        // outer cursor scope. Reading never advances cadence or solves a
        // future again; 633 applies only its O(1) live steering transform.
        internal bool TryPoint(Projectile shot,out Vector2 point)
        {
            point=default(Vector2);Controlled entry;
#if JMR_AIM_LIGHT
            if(Prediction.AimLightTrace.PrismConsuming)
            {
                Prediction.AimLightTrace.PrismPointCheck(combat);
                if(!Prediction.AimLightTrace.Gate(Prediction.AimLightTrace.PrismGate.Registry,shots.TryGetValue((int)shot.key,out entry)) || !Prediction.AimLightTrace.Gate(Prediction.AimLightTrace.PrismGate.ProjectileReference,ReferenceEquals(entry.Shot,shot)))return Prediction.AimLightTrace.PrismPoint(false,point,"source-rejected");
                Prediction.AimLightTrace.PrismSource(entry.Source);
                if(!Valid(entry))return Prediction.AimLightTrace.PrismPoint(false,point,"source-rejected");
            }
            else
#endif
            if(!shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot) || !Valid(entry))return false;
            // AI078 never reads the cursor. Its separate native Kill receipt
            // is the consumer; ordinary AI must neither inspect the target nor
            // retire that prepared receipt while waiting for the actual Kill.
            if(entry.Type==444)return false;
            if(!combat.Attack.BasicPermission || !combat.Attack.CurrentReceiver)
            {
#if JMR_AIM_LIGHT
                Prediction.AimLightTrace.PrismPoint(false,point,"permission-or-receiver-rejected");
#endif
                return false;
            }
            EnsureNavigation(entry);
            // The native next-action split copies this birth-action direction.
            // Do not replace it with held navigation, or lend a cursor once the
            // cadence has released. The autonomous child is never registered.
            if(entry.ManagedYoyo)
            {
                if(!combat.Use.ManagedYoyoHeld(shot))return false;
                if(combat.Attack.OriginalAttackPredictionAllowed && entry.YoyoEnhanced && entry.Ammo!=null && entry.Ammo.IdentityMatches(combat.Player,entry.Source.Weapon) && entry.Born==Main.GameUpdateCount && environmentState.Current && terrain.Unchanged && combat.Attack.TimelineCurrent(preparedTimeline) && entry.Target.Equals(observation.Selection.Target))
                {point=entry.YoyoPoint;combat.Attack.RecordControlInput(point,shot,HostAttackInputKind.Enhanced);return true;}
                HostAttackInput basic;if(!combat.Attack.TryBasicInput(combat.Player,entry.Source.Weapon,shot,HostAttackPhase.Projectiles,out basic))return false;
                point=basic.Point;combat.Attack.RecordInput(basic);return true;
            }
            // These predicates are vanilla's actual cursor-reading windows.
            // A sealed child, released missile, returning ball/flail or bubble
            // AI cannot obtain control by falling back from a missing contact.
            bool consumes=entry.Type==1035?HostWhipAttack.Consumes(shot):entry.Navigation!=null?combat.Player.channel && shot.ai[0]>=0:
                HostDirectionalControl.Handles(entry.Type)?HostDirectionalControl.Consumes(combat.Player,shot):HostHeldAttack.Handles(entry.Type)?HostHeldAttack.Consumes(combat.Player,shot):HostGuidedAttack.Handles(entry.Type) && HostGuidedAttack.Consumes(combat.Player,shot);
#if JMR_AIM_LIGHT
            Prediction.AimLightTrace.Gate(Prediction.AimLightTrace.PrismGate.Consumes,consumes);
#endif
            if(!consumes)return false;
            if(TryEnhancedPoint(shot,out point)){
                var logicalPoint=point;
                if(shot.type==633)point=HostPrismSteering.Point(combat.Player.RotatedRelativePoint(combat.Player.MountedCenter),shot.velocity,logicalPoint,combat.Player.gravDir);
                combat.Attack.RecordControlInput(point,shot,HostAttackInputKind.Enhanced,shot.type==633?AttackPointSemantics.Direction:entry.Solution.HasPoint?entry.Solution.PointSemantics:entry.Navigation!=null || entry.Guided!=null?AttackPointSemantics.WorldPoint:entry.Contact?.PointSemantics??AttackPointSemantics.Unknown);
#if JMR_AIM_LIGHT
                Prediction.AimLightTrace.PrismLogicalPoint(logicalPoint);
                Prediction.AimLightTrace.PrismPoint(true,point,"enhanced");
#endif
                return true;}
            HostAttackInput input;
            if(!combat.Attack.TryBasicInput(combat.Player,entry.Source.Weapon,shot,HostAttackPhase.Projectiles,out input))
            {
#if JMR_AIM_LIGHT
                Prediction.AimLightTrace.PrismPoint(false,point,"basic-rejected");
#endif
                return false;
            }
            var basicLogicalPoint=input.Point;point=basicLogicalPoint;
            // Basic retains its current-only permission and receiver contract.
            // Prediction availability must not switch 633 between incompatible
            // steering laws: both paths transform only the accepted point.
            if(shot.type==633){point=HostPrismSteering.Point(combat.Player.RotatedRelativePoint(combat.Player.MountedCenter),shot.velocity,point,combat.Player.gravDir);combat.Attack.RecordControlInput(point,shot,HostAttackInputKind.Basic,AttackPointSemantics.Direction);}
            else combat.Attack.RecordInput(input);
#if JMR_AIM_LIGHT
            Prediction.AimLightTrace.PrismLogicalPoint(basicLogicalPoint);
            Prediction.AimLightTrace.PrismPoint(true,point,"basic");
#endif
            return true;
        }
        private bool TryEnhancedPoint(Projectile shot,out Vector2 point)
        {
            point=default(Vector2);if(!combat.Attack.OriginalAttackPredictionAllowed)return false;Controlled entry;if(!shots.TryGetValue((int)shot.key,out entry) || !ReferenceEquals(entry.Shot,shot))return false;
            // Bubble AI never reads the cursor. Its separate Kill receipt must
            // survive these natural AI calls, including a stationary bubble
            // whose current and expiry origins are exactly the same.
            if(entry.Type==444 || HostPulseAttack.Handles(entry.Type))return false;
            if(!combat.Attack.CurrentReceiver){Retire(entry);return false;}
            if(!Valid(entry) || entry.Prepared!=Main.GameUpdateCount || entry.Contact==null && !entry.HasPoint || !observation.Selection.HasTarget || !entry.Target.Equals(observation.Selection.Target) || !combat.Attack.TimelineCurrent(preparedTimeline))
            {Retire(entry);return false;}
            // A real knock/teleport or firing-stage change invalidates this
            // point. A life/immune-only change does not invalidate direction;
            // this model never leased the complete future damage history.
            if(FiniteHeld(entry.Type) && (!ProjectileTimelineCurrent(preparedTimeline) || entry.Type==705 && entry.PhoenixCounter!=combat.Player.phantomPhoneixCounter ||
                entry.HeldOwnerCenter!=combat.Player.RotatedRelativePoint(combat.Player.MountedCenter) || entry.HeldScale!=entry.Shot.scale || entry.HeldRotation!=combat.Player.fullRotation || entry.HeldGravity!=combat.Player.gravDir))
            {RejectDependencies(entry);return false;}
            // Direct navigation already proves a bounded executable point; its
            // later family Contact is a separate observation. Native NPC motion
            // between Player and AI can retire that Contact's chase snapshot
            // without revoking the original terrain/player/timeline input.
            // A route nominated through another receiver keeps the full family
            // lease in Navigation.Current instead. Preview always keeps Obstacles.
            if(!environmentState.Current || entry.Navigation==null && entry.Obstacles!=null && !(FiniteHeld(entry.Type)?entry.Obstacles.HeldControllerUnchanged:entry.Obstacles.Unchanged) || !terrain.Unchanged)
            {RejectDependencies(entry);return false;}
            if(entry.Type==1035){point=entry.Point;return HostWhipAttack.Consumes(shot);}
            if(HostDirectionalControl.Handles(entry.Type)){point=entry.Point;return HostDirectionalControl.Consumes(combat.Player,shot);}
            if(HostHeldAttack.Handles(entry.Type))
            {
                if(!HostHeldAttack.Consumes(combat.Player,shot))return false;
                if(entry.Ammo!=null && !entry.Ammo.IdentityMatches(combat.Player,combat.Player.HeldItem)){entry.Contact=null;entry.HasPoint=false;return false;}
                point=entry.Point;return true;
            }
            if(entry.Navigation!=null)
            {
                if(!entry.HasPoint || !combat.Player.channel || shot.ai[0]<0){entry.Contact=null;entry.HasPoint=false;return false;}
                if(!entry.Navigation.Current(combat.Player)){RejectDependencies(entry);return false;}
                point=entry.Point;return true;
            }
            if(entry.Guided==null || !entry.HasPoint || !HostGuidedAttack.Consumes(combat.Player,shot)){entry.Contact=null;entry.HasPoint=false;return false;}
            if(!entry.Guided.Current(combat.Player)){RejectDependencies(entry);return false;}
            point=entry.Point;return true;
        }
    }
}
