using System;
using System.Collections.Generic;
using System.Reflection;
using JueMingR.Features.Combat;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private static readonly Func<Player, Item, bool, bool> nativeCanUse =
            (Func<Player, Item, bool, bool>)Delegate.CreateDelegate(typeof(Func<Player, Item, bool, bool>),
                typeof(Player).GetMethod("ItemCheck_CanUse", BindingFlags.Instance | BindingFlags.NonPublic));
        internal Dictionary<Guid, Actor>.ValueCollection ActiveActors => actors.Values;
        internal bool HasActors {get{return bodies.Count!=0;}}
        private static void IdleAim(Actor a)
        {
            // A loaded character has not spawned yet. No-target/disabled aim
            // follows this body's current position, never the old load/world
            // or dead target. Do not call this for budget-delayed valid shots.
            a.Aim=a.Body.Center;a.HasAim=a.WasUsing=false;
            a.AimTimeline=null;a.AimTerrain=null;a.AimRevision=0;a.AimPlayer=null;
        }
        internal void DrainCompanionInput(Actor actor)
        {
            ReleaseManualHand(actor);
            var p = actor.Body;
            p.controlLeft = p.controlRight = p.controlJump = p.controlDown = p.controlUp = p.controlUseItem =
                p.controlUseTile = p.controlHook = p.controlThrow = p.controlMount = p.controlDash =
                p.controlQuickHeal = p.controlQuickMana = p.controlArmorSetAbility = false;
            if (p.altFunctionUse == 1) p.altFunctionUse = 0; // Staged, not an active alt-use animation.
            actor.Mobility.Prepared = actor.Mobility.HandPressed = false;
            actor.FishingLine.Gear.ManualLoadout = -1;
            ReturnBorrowedTool(actor);
            actor.Combat.ResetHand();
            actor.Combat.Armed = default;
            actor.WasUsing = false;
            var hand = actor.TaskWorldHand;
            if (hand != null)
            {
                hand.Pressed = false;
                hand.Cancelled = true;
                if (!hand.Submitted && !hand.InheritedSwing)
                    ReleaseWorldHand(actor, hand);
            }
            CancelUnstartedRecallItems(actor);
        }

        internal void Control(Actor a)
        {
            var p=a.Body;
            if (a.DrainingActions)
            {
                // Keep native clocks and hand release, but do not run any
                // scheduler, assistance, recovery, or prospective hand work.
                DrainCompanionInput(a);
                FinishMobilityHand(a);
                RunCompanionItemOnce(a); // In drain this only finishes/restores an original use.
                return;
            }
            bool mobilityHand=FinishMobilityHand(a);
            ReturnBorrowedTool(a);
            if((p.selectedItem<0 || p.selectedItem>=CompanionBehavior.MainInventorySlots) && FreeHand(p))p.selectedItemState.Select(0);
            p.controlLeft=p.controlRight=p.controlJump=p.controlDown=p.controlUp=p.controlUseItem=p.controlUseTile=p.controlHook=p.controlThrow=false;
            if(p.dead || !p.active){RetireTaskForBodyChange(a,"队友死亡或身体已失效。");a.TaskLastFeet=null;CancelCompanionItemOnce(a);a.Combat.ResetHand();a.Status="等待复活";return;}
            var behavior=a.Preferences;
            bool attackEnabled = TaskAttackEnabled(a) || PreparesCeaseFireTakeover(a);
            bool taskPaused = (a.TaskWork ?? a.ContinuousSiteFishing?.Job)?.Paused == true;
            var combat=a.Combat;
            combat.Armed = default;
            var fishing = a.Fishing;
            if (fishing != null) a.Behavior.RefreshFishingThreats(p, fishing.Threats);
            var order = OrderOf(a);
            a.Behavior.ConstructionThreats = order?.Threats;
            if (order != null) ObserveConstructionThreat(a, order);
            bool defending = order?.LastThreat != null;
            EnsureTaskSearchFrame();
            bool planning = PlanningEligible(a) && (ReferenceEquals(a, tacticalPlanningActor) || actors.Count == 1);

            // Native recovery can coexist with movement and an active hand.
            // Read its result before selecting the next actual item action.
            if(a.Mobility.Generation!=a.Generation)a.Mobility.Reset(a.Generation);
            a.Mobility.ObserveGrapple(p);
            // Equipment gestures can commit before this native Update has
            // recalculated movement. Do not launch on the prior physics.
            a.Mobility.AwaitingEquipmentObservation=a.TileReachPending;
            if(planning || !a.Mobility.Observed.Ready)RefreshMobilitySources(a);
            bool handless = HandlessShape(p);
            bool manualItem = mobilityHand || RunCompanionItemOnce(a);
            bool directed = StageManualHand(a,manualItem);
            bool manualSupply = manualItem || directed;
            var manualCommand = a.Supplies.Once;
            if (!manualSupply || handless && manualCommand != null && manualCommand.Kind != CompanionSupplyKind.Life)
                TryCompanionLife(a);
            else ObservePaidNurseRecovery(a);
            bool afterShapeExit = handless && !p.cursed && !p.CCed;
            if(attackEnabled && planning && (!p.noItems || afterShapeExit) && !p.CCed)
                ChooseAttacks(a,behavior,afterShapeExit);
            if(!attackEnabled)combat.Reset();
            var chosen=combat.Choice;
            Vector2 point=Vector2.Zero;
            int manaCost=0;
            bool proven = false;
            bool valid=attackEnabled && !handless && CurrentAttack(a,chosen,out manaCost,out point,out proven);
            var liveHand = combat.ActiveUse?.Choice ?? default;
            if (attackEnabled && !handless && p.channel && liveHand.SameWeapon(p) && !liveHand.SamePair(chosen) &&
                ControlledShot(a, liveHand.Weapon) != null && CurrentAttack(a, liveHand, out int liveCost, out var liveAim, out bool liveOpening))
            {
                // The live native controller can hold its exact receiver
                // until ordinary release. Ranking another weapon each sweep
                // cannot interrupt a still usable paid action.
                chosen = liveHand; valid = true; manaCost = liveCost; point = liveAim; proven = liveOpening;
            }
            // Prospective equipment and aim can ask for a shape change.
            // Only the later ordinary hand check can stage the attack itself.
            bool attackAfterExit = afterShapeExit && attackEnabled &&
                (CurrentAttack(a,chosen,out int futureCost,out _,out bool futureOpening,afterShapeExit: true) && futureOpening &&
                    (futureCost <= p.statMana || behavior.ManaRecoveryEnabled || CanNativeMana(a)) ||
                 CurrentAttack(a,combat.ReadyChoice,out futureCost,out _,afterShapeExit: true) && futureCost <= p.statMana);
            bool continuingAttack = valid && p.channel && chosen.SamePair(liveHand) && ControlledShot(a, chosen.Weapon) != null;
            bool clearOpening=valid && (proven || continuingAttack || manaCost > p.statMana) || attackAfterExit, waitingForMana=false;
            int heldSlot=directed || handless || p.noItems || p.CCed || p.cursed ? -1 : CompanionHeldSlot(a, includeAutomatic: !manualSupply);
            bool buff=!manualSupply && heldSlot<0 && CompanionBuffPending(a);
            var pursuit=combat.Pursuit;
            var movementTarget=TargetCurrent(a,pursuit.Target,pursuit.TargetGeneration)?pursuit.Target:null;
            bool maintainMeleeApproach = valid && chosen.CloseCombat && ReferenceEquals(chosen.Target, movementTarget) &&
                chosen.TargetGeneration == pursuit.TargetGeneration;
            bool fishingTail = a.FishingLine.Ending;
            if (!fishingTail) PrepareFishingLocation(a);
            fishingTail = a.FishingLine.Ending;
            a.Behavior.OwnerTrail=FishingFollowsOwner(a)?ObserveFollowOwner():null;
            a.Behavior.TaskTravel = fishingTail ? null : a.TaskTravel;
            a.Behavior.TaskControlId = a.TaskControlId;
            var withdrawal = OrderOf(a)?.Exit;
            // Only a red excavation may offer an exit step. Reaching an
            // existing crest after building never authorizes a new edit.
            a.Behavior.Navigator.ReturningFromSite = withdrawal?.Returning == true && !withdrawal.Recovering && withdrawal.Crest == null;
            a.Behavior.Navigator.TemporaryStepSpent = withdrawal?.Offered == true;
            a.Behavior.TaskCombat = a.TaskCombat;
            a.Behavior.EffectiveFollow = FishingFollowsOwner(a);
            CompanionMobilityFrame frame;
            using (CompanionNativeContact.BeginReadScope())
                frame = a.Behavior.DecideMobility(p,owner,behavior,planning,movementTarget,pursuit.CloseCombat,clearOpening,pursuit.Weapon,
                    a.Mobility, maintainMeleeApproach, taskPaused || fishingTail ? null : a.Fishing);
            // Do not deliver standby corrections or the next route until the
            // outgoing line settles. Native emergency/tactical goals still run.
            if (fishingTail && !frame.TemporaryGoal && !frame.EmergencyHand)
                frame = new CompanionMobilityFrame { Status = "等待收尾" };
            var navigator = a.Behavior.Navigator;
            var movementDependency = navigator.AwaitingCell;
            var routeDependency = navigator.AwaitingRouteCell;
            // Safety movement and owner contact can need different sections.
            // Neither owns the current task's destination route or its budget.
            if (movementDependency is Point missingContact && missingContact != routeDependency)
                RegisterNavigationTerrain(a, missingContact);
            if (!fishingTail && routeDependency is Point missingRoute)
            {
                var travel = a.TaskTravel;
                bool taskRoute = !taskPaused && !frame.TemporaryGoal && !navigator.TemporaryControl && travel?.FollowOwner == false;
                RegisterNavigationTerrain(a, missingRoute, taskRoute ? travel : null);
            }
            if (a.TaskTravel != null)
            {
                a.TaskTravel.Temporary = fishingTail || frame.TemporaryGoal || defending;
                if (!a.TaskTravel.Temporary && !a.TaskTravel.FollowOwner && a.Fishing == null)
                    a.TaskTravel.Arrived = a.Behavior.Navigator.TaskArrived(p,a.TaskTravel.Feet);
            }
            ObserveFishingApproach(a, frame);
            // Urgent movement may use the next legal hand edge before queued
            // automatic buffs or growth. The manual command keeps its own turn,
            // and StageMobility still waits for any actual native hand tail.
            // Hover landing is separate from handless form recovery. Keep
            // the compact body through the passage, then request a checked
            // exit before sitting or casting. Only the next observed body can
            // acquire the rod, even if the native exit succeeds this frame.
            bool fishingExit = fishing?.Hold == true && !fishingTail && !taskPaused && !frame.TemporaryGoal;
            mobilityHand=StageMobility(a,frame,manualSupply || !frame.EmergencyHand && (heldSlot>=0 || buff || a.TaskWorldHand != null),
                handless && (manualCommand != null || attackAfterExit || fishingExit), valid && proven && manaCost <= p.statMana && !manualSupply, out var delivery) || mobilityHand;
            a.Behavior.RecordMovementDelivery(delivery);
            if (behavior.AutoTeleportEnabled && behavior.AutoTeleportBlockedEnabled && FishingFollowsOwner(a))
                CaptureAutoTeleportMovement(a, delivery, frame.TemporaryGoal);

            bool taskWorldHand = StageWorldTaskHand(a, !defending && !fishingTail && !mobilityHand && !manualSupply && !frame.TemporaryGoal && heldSlot < 0);
            bool occupiedHand = mobilityHand || manualSupply || a.Supplies.LifeFrame == Main.GameUpdateCount || heldSlot >= 0 || buff || taskWorldHand;
            if (fishing != null)
            {
                if (!occupiedHand && valid && !fishing.Defending && manaCost > p.statMana &&
                    CurrentAttack(a, combat.ReadyChoice, out int readyCost, out var readyPoint) && readyCost <= p.statMana)
                { chosen = combat.ReadyChoice; point = readyPoint; manaCost = readyCost; }
                UpdateFishingDefense(a, chosen, point, manaCost, valid && !occupiedHand);
            }
            bool preemptFishing = occupiedHand || fishing?.Defending == true || attackAfterExit || frame.TemporaryGoal || taskPaused && !fishingTail;
            bool fishingReady = !fishingTail && a.Fishing?.Hold == true && !a.Fishing.SeatPending && !handless;
            if (HasTaskSearchGrant(a) && fishingReady && !preemptFishing) AdvanceFishingSearch(a);
            bool fishingHand = TickFishingLine(a, fishingReady, FishingPagePauses(a), preemptFishing);
            bool finishingNativeReel = fishingTail && a.FishingLine.PullReceived && !frame.EmergencyHand;
            bool attackHand = valid && !finishingNativeReel &&
                (fishing == null || fishing.Defending && !a.FishingLine.Gear.Active && !a.TileReachPending && !occupiedHand);

            // This is an opportunistic hand only. Navigation, already staged
            // maintenance, native bites and live combat keep their decision.
            if (behavior.AutoCaptureEnabled)
            {
                if (valid || movementTarget != null || combat.StartedAttack || frame.TemporaryGoal ||
                    frame.EmergencyHand || fishing?.Defending == true || fishing?.Threats.Danger == true ||
                    attackEnabled && TargetCurrent(a,combat.InspectSwing.Target,combat.InspectSwing.TargetGeneration))
                    a.LastCaptureThreat = Main.GameUpdateCount;
            }
            else a.Capture = null;
            bool catching = behavior.AutoCaptureEnabled && !fishingHand && !preemptFishing &&
                !handless && !attackHand && !valid && movementTarget == null && !frame.EmergencyHand &&
                frame.Activation == CompanionMovementActivation.None && (fishing == null || fishingReady) &&
                TryCaptureNearby(a);

            // A pending exclusive maintenance action owns the release edge.
            // ItemCheck and live projectiles finish their normal animation and
            // channel; no other policy may reassert use during that interval.
            if(mobilityHand || taskWorldHand)combat.ResetHand();
            else if(heldSlot>=0 || buff)
            {
                combat.ResetHand();
                SetAttackTarget(a,null);
                if(FreeHand(p) && p.releaseUseItem)
                {
                    if(heldSlot>=0)
                    {
                        p.selectedItemState.Select(heldSlot);
                        p.controlUseItem=true;
                        BeginCompanionHeldItem(a,heldSlot);
                    }
                    else TryCompanionBuff(a);
                }
            }
            else if(fishingHand || catching)combat.ResetHand();
            else if(attackEnabled && !finishingNativeReel && !occupiedHand && fishing == null && !handless && FreeHand(p) && p.releaseUseItem &&
                combat.InspectSwing.SameWeapon(p) && TargetCurrent(a, combat.InspectSwing.Target, combat.InspectSwing.TargetGeneration))
            {
                // A cold preferred weapon can briefly occupy the ordinary
                // selection edge so this actor's natural idle Animate supplies
                // its own frame. It spends no item or animation and yields to
                // any pending native maintenance/mobility action.
                p.selectedItemState.Select(combat.InspectSwing.Slot);
                combat.ExaminedSwing = combat.InspectSwing.Weapon;
                combat.InspectSwing = default;
                combat.ResetHand();
            }
            else if(attackHand && !manualSupply)
            {
                if(manaCost>p.statMana)
                {
                    bool continued=p.channel && chosen.Slot==p.selectedItem && chosen.Weapon.channel;
                    bool canRestore=continued || FreeHand(p) && NativeAttackAllowed(a,chosen,point,manaCost);
                    if(canRestore)TryCompanionMana(a,chosen.Weapon);
                    else if(FreeHand(p))combat.Reject(chosen,Main.GameUpdateCount);
                    if(!canRestore || manaCost>p.statMana && !CanNativeMana(a))
                    {
                        chosen=combat.ReadyChoice;
                        valid=CurrentAttack(a,chosen,out int fallbackFee,out point) && fallbackFee<=p.statMana;
                        waitingForMana=canRestore && !valid;
                    }
                }
                if(valid)ApplyAttack(a,chosen,point);
                else combat.ResetHand();
            }
            else combat.ResetHand();

            if(!attackEnabled || !valid || fishing != null && !attackHand)
            {
                // A released channel still has an exact live controller to
                // observe before ItemCheck delivers its native release edge.
                var continuing = combat.ActiveUse?.Choice ?? default;
                if (p.channel && continuing.SameWeapon(p) && TargetCurrent(a, continuing.Target, continuing.TargetGeneration))
                    SetAttackTarget(a, continuing.Target);
                else SetAttackTarget(a,null);
                if(!fishingHand && !catching && FreeHand(p) && a.Supplies.HeldOnce == null)IdleAim(a);
            }
            a.Status=frame.Status;
            if(frame.Status=="停留" && attackEnabled && combat.NearbyCount>0)
            {
                if(heldSlot>=0 || buff)a.Status="准备使用物品";
                else if(combat.StartedAttack && (p.itemAnimation>0 || p.channel))a.Status="正在攻击";
                else if(waitingForMana)a.Status="等待魔力恢复";
                else if(!valid)a.Status=clearOpening?"等待武器可用":movementTarget!=null?"等待可攻击位置":"等待可用武器或弹药";
            }
            if(a.Fishing != null && !frame.TemporaryGoal && !preemptFishing && a.Fishing.Status != null)
                a.Status = a.Fishing.Status;
            if (defending)
                a.Status = combat.StartedAttack ? "正在反击" : "施工避险中";
            else if (order != null && !frame.TemporaryGoal)
                a.Status = order.Recalling ? "正在传送" : order.Site.Blue == null ? "正在拆除" : "正在搭建";
            // Navigation may still move the body. Apply the manual aim after
            // the ordinary idle/attack paths have released their old aim.
            if(directed) ApplyManualHand(a);
        }

        internal bool ManualReviveState(Guid id, out bool canRevive, out string reason)
        {
            canRevive = false;
            reason = null;
            if (!actors.TryGetValue(id, out var actor) || !actor.Ready || actor.Closing || actor.Faulted ||
                !actor.Body.active || !actor.Body.dead || !ReferenceEquals(Owned(actor.Body), actor) ||
                !profiles.OwnsActivation(id, actor.Generation) || !ReferenceEquals(world, Main.ActiveWorldFileData) ||
                !ReferenceEquals(owner, Main.ActivePlayerFileData?.Player) || actor.Profile.PermanentlyDead || actor.PermanentDeathPending || actor.Body.ghost ||
                actor.Preferences.AutoRespawn)
                return false;
            if(!ReviveChannelAvailable(actor))
            {
                reason="队友正在离场，不能复活。";
                return true;
            }
            int seconds = RespawnSeconds(actor.Body);
            canRevive = seconds == 0;
            if (!canRevive) reason = ManualReviveCountdown(seconds);
            return true;
        }

        private static int RespawnSeconds(Player body) => (Math.Max(0, body.respawnTimer) + 59) / 60;

        private static string ManualReviveCountdown(int seconds) => "还剩 " + seconds + " 秒";

        internal bool TryManualRevive(Guid id, long ownerSession, long activation, long dataEpoch, Player expectedBody)
        {
            if (ownerSession != CreationSessionToken || !actors.TryGetValue(id, out var actor) ||
                actor.Generation != activation || actor.Profile.DataEpoch != dataEpoch ||
                !ReferenceEquals(actor.Body, expectedBody) || !ManualReviveState(id,out bool allowed,out _) || !allowed)
                return Result(false, "队友状态已变化，未执行复活。");

            return ReviveBody(actor,true);
        }

        private static bool FreeHand(Player p)
        { return !p.UsingOrReusingItem && p.itemTime<=0; }

        private void UpdateFishingDefense(Actor actor, CompanionAttackChoice weapon, Vector2 point, int manaCost, bool canAttack)
        {
            var fishing = actor.Fishing;
            var body = actor.Body;
            uint now = Main.GameUpdateCount;
            if (fishing.Defending)
            {
                if (actor.Preferences.AttackEnabled && fishing.Threats.Count > 0) fishing.LastDefenseThreat = now;
                if (now - fishing.LastDefenseThreat >= 36 && FreeHand(body) && !body.channel && !body.selectedItemState.HasBufferedChange)
                    fishing.Defending = false;
                return;
            }
            // Evasion and a tentative path leave fishing gear and rod alone.
            // The next real weapon edge owns gear only after admission and,
            // for a mana item, payment or a currently usable native source.
            if (!canAttack || !FishingHandFree(body) || body.channel || !NativeAttackAllowed(actor, weapon, point, manaCost)) return;
            if (manaCost > body.statMana && !CanNativeMana(actor))
            {
                TryCompanionMana(actor, weapon.Weapon);
                if (manaCost > body.statMana) return;
            }
            fishing.Defending = true;
            fishing.LastDefenseThreat = now;
        }

        private static bool NativeAttackAllowed(Actor a,CompanionAttackChoice choice,Vector2 point,int prospectiveMana=0)
        {
            using(var scope=CompanionHooks.Enter(a,point))
            {
#if DEBUG
                a.Combat.NativeAdmissions++;
#endif
                if(choice.Weapon.sentry && !scope.TileInteractionReady)return false;
                var body=a.Body;
                // A potion is admissible only if mana is the outstanding
                // condition. ManaV2 already ignores the fee in its pure query.
                // Classic mana uses the same query on a private body view.
                if(prospectiveMana>body.statMana && !Terraria.Testing.DebugOptions.ManaV2)
                {body=HostMeleeAttack.PlayerCopy(body);body.statMana=prospectiveMana;}
                return nativeCanUse(body,choice.Weapon,false);
            }
        }

        private static void SetAttackTarget(Actor a,NPC target)
        {
            if(!ReferenceEquals(a.Target,target) || a.TargetGeneration!=(target?.generation??0))
            {a.HasAim=false;a.AimTimeline=null;a.AimTerrain=null;a.AimPlayer=null;}
            a.Target=target;a.TargetGeneration=target?.generation??0;
        }

        private void ApplyAttack(Actor a,CompanionAttackChoice choice,Vector2 point)
        {
            var p=a.Body;var combat=a.Combat;
            if(p.selectedItem!=choice.Slot)
            {
                if(!FreeHand(p) || !p.releaseUseItem){combat.ResetHand();return;}
                p.selectedItemState.Select(choice.Slot);
                a.HasAim=false;
            }
            SetAttackTarget(a,choice.Target);
            a.Aim=point;
            combat.ActiveSlot=choice.Slot;combat.Hand=choice;
            if(combat.LastSlot!=choice.Slot || !ReferenceEquals(combat.LastWeapon,choice.Weapon))
            {combat.LastSlot=choice.Slot;combat.LastWeapon=choice.Weapon;combat.SelectedTick=Main.GameUpdateCount;}
            var item=choice.Weapon;
            // Semi-auto, summon and sentry starts require a real previous
            // release. Held/ticking hands keep their input until the native
            // owner or this frame's scheduler asks for an ordinary release.
            p.controlUseItem=p.releaseUseItem || p.channel || !DoesStaySummoned(item) &&
                (item.autoReuse || p.autoReuseAllWeapons || !FreeHand(p));
            // Native spinning flails only hit nearby receivers while held.
            // Let the real release throw at an enemy outside that ellipse,
            // then keep releasing until the original projectile returns.
            if(HostFlailAttack.Weapon(item) && ControlledShot(a,item) is Projectile flail &&
                (flail.ai[0]!=0 || flail.localAI[1]>=13 && DistanceToReceiveBox(p,choice.Target)>40))p.controlUseItem=false;
            a.WasUsing=p.controlUseItem;
            if(point.X!=p.Center.X && p.itemAnimation<=0)p.ChangeDir(point.X>p.Center.X?1:-1);
        }
        internal void PrepareUse(Actor a)
        {
            var p=a.Body;
            // The manual item's captured actor-local aim also owns delayed
            // native effects until the real hand returns its selected slot.
            if(a.Supplies.HeldOnce!=null || a.Supplies.RestoreSelection>=0)return;
            if(PrepareBorrowedTool(a))return;
            if(PrepareFishingUse(a))return;
            var hand=a.Combat.Hand;
            if(p.controlUseItem && hand.Weapon!=null)
            {
                if (a.Fishing != null) a.Behavior.RefreshFishingThreats(p, a.Fishing.Threats);
                Vector2 point;
                // Player.Update may move the body and can change what the
                // current weapon geometry reads before native ItemCheck.
                a.Combat.ShotTerrainTick = UInt32.MaxValue;
                if(p.selectedItem!=hand.Slot || a.Fishing != null && (!a.Fishing.Defending || a.FishingLine.Gear.Active || a.TileReachPending) ||
                    !CurrentAttack(a,hand,out int fee,out point) || fee>p.statMana && !CanNativeMana(a))
                {p.controlUseItem=false;a.WasUsing=false;}
                else a.Aim=point;
            }
            if (CompanionItemRules.MeleeTool(hand.Weapon))
            {
                // Recompute after movement, at the last use edge. The melee
                // box follows facing and animation, mining follows tileTarget.
                if (p.controlUseItem && !TryToolSwingAim(p,hand.Weapon,a.Aim,out a.Aim))
                {p.controlUseItem=false;a.WasUsing=false;}
            }
            else PrepareAttackAim(a, hand);
            if(p.controlUseItem && hand.Weapon!=null && p.releaseUseItem && FreeHand(p))
            {
                // Check the actual weapon-specific gate at this final aim.
                // Native ItemCheck still owns the start and payment.
                if(!NativeAttackAllowed(a,hand,a.Aim))
                {a.Combat.Reject(hand,Main.GameUpdateCount);p.controlUseItem=false;a.WasUsing=false;}
            }
            ArmAttackReceipt(a, hand);
        }

        private void PrepareAttackAim(Actor a, CompanionAttackChoice hand)
        {
            var p=a.Body;
            if(a.Target==null || !NpcTilePhysicsKnown(a.Target) || DoesStaySummoned(p.HeldItem))return;
            var controlled = ControlledShot(a, p.HeldItem);
            // Vanilla's modern flail uses the cursor to spin and launch
            // from phase zero. Once thrown, its still-owned projectile
            // holds the hand and runs native physics, hit checks and return
            // without an aim input. Keep planning the next spin or release.
            if (AutonomousFlail(p, controlled)) return;
            bool fresh=FreshNpcObservation(a.Target);
            if(fresh && aimStep!=Main.GameUpdateCount && aimSelectionStep!=Main.GameUpdateCount)
            {
                aimSelectionStep=Main.GameUpdateCount;aimSelected=null;
                // Least recently offered eligible role wins this coherent
                // window. Dead/disabled/faulted/no-target/stale roles cannot
                // monopolize another target's fresh packet phase.
                foreach(var candidate in actors.Values)
                {
                    var body=candidate.Body;var n=candidate.Target;
                    if(!candidate.Ready || candidate.Closing || candidate.Faulted || body.dead ||
                        !(TaskAttackEnabled(candidate) || PreparesCeaseFireTakeover(candidate)) || body.noItems || body.CCed ||
                        !TargetCurrent(candidate,n,candidate.TargetGeneration) || !FreshNpcObservation(n) ||
                        body.HeldItem.shoot<=0 || !CompanionItemRules.WeaponEligible(body.HeldItem) || DoesStaySummoned(body.HeldItem))continue;
                    if (AutonomousFlail(body, ControlledShot(candidate, body.HeldItem))) continue;
                    if(aimSelected==null || candidate.LastAimAttempt<aimSelected.LastAimAttempt)aimSelected=candidate;
                }
            }
            // The opportunity to capture a coherent sample is independent of
            // a semi-auto release edge. Only native ItemCheck may actually use
            // the item. Selection is O(team) once per world step, with no
            // per-candidate visibility rays and one shared enhancement budget.
            bool capture=fresh && ReferenceEquals(a,aimSelected) && aimStep!=Main.GameUpdateCount;
            if(capture){aimStep=Main.GameUpdateCount;a.LastAimAttempt=++aimAttempt;}
            if(!capture && a.AimTimeline==null)return;
            // One shared enhancement allowance, never one human-sized budget
            // per actor. Exhaustion retains legal basic input and movement.
            using(work.Enter(Main.GameUpdateCount))
            {
                try
                {
                    long revision=NpcObservationRevision(a.Target);
                    if(a.AimRevision!=revision){a.AimTimeline=null;a.AimTerrain=null;a.AimPlayer=null;a.AimRevision=revision;}
                    // Raw AI clocks belong to the last server 23, not the
                    // geometry-only interpolation between packets. Capture a
                    // model only from a fresh coherent sample. Its immutable
                    // timeline may still be consumed at its real age while
                    // identity, player premise, geometry and cells stay valid.
                    var point=HostAttackAim.ActorPoint(a.Body,a.Target,session,prediction,ref a.AimTimeline,ref a.AimTerrain,capture,NpcSampleTick(a.Target),ref a.AimPlayer,ref a.AimPlayerTick,ref a.AimPlayerAnchor,controlled,out HostAttackSolution result);
                    // A controller's solve uses the exact live shot phase. It
                    // may steer this action but cannot license a future hand.
                    if(controlled==null && hand.Weapon!=null && hand.SameWeapon(p) && ReferenceEquals(hand.Target,a.Target))
                    {
                        RememberAttackProof(a,hand,result,a.AimTerrain);
                        if(result.Reachability==HostAttackReachability.Blocked){p.controlUseItem=false;a.WasUsing=false;}
                    }
                    else if (controlled != null && result.Reachability == HostAttackReachability.Blocked)
                    {
                        // This is the live controller's obstruction. Release
                        // via ItemCheck and keep ownership of its native tail.
                        BlockedAttack(a, controlled);
                        p.controlUseItem = false;
                        a.WasUsing = false;
                    }
                    if(result.Reachability==HostAttackReachability.Reachable)a.Aim=point;
                    a.HasAim=result.Reachability==HostAttackReachability.Reachable;
                }
                catch(CombatPredictionBudgetExceededException){}
            }
        }
        private static bool AutonomousFlail(Player body, Projectile shot) =>
            shot != null && shot.aiStyle == 15 && HostFlailAttack.Handles(shot.type) && !HostHeldAttack.Consumes(body, shot);

        internal Vector2 ProjectileAim(Actor a,Projectile projectile)
        {
            if(projectile.type==Terraria.ID.ProjectileID.LaserDrill && TryMiningProjectileAim(a,projectile,out var miningPoint))return miningPoint;
            if(projectile.type!=633)return a.Aim;
            var view=new HostPrismSteering.View(a.Body.Center-new Vector2(960,540),1920,1080,1);
            return HostPrismSteering.PointInView(a.Body.RotatedRelativePoint(a.Body.MountedCenter),projectile.velocity,a.Aim,a.Body.gravDir,view);
        }
        internal void AfterBody(Actor a)
        {
            if(a.Body.dead) ReleaseManualHand(a);
            if(a.Profile.PermanentlyDead || a.PermanentDeathPending)return;
            if (a.DrainingActions)
            {
                if (a.TaskWorldHand?.Submitted == true || a.TaskWorldHand?.InheritedSwing == true) AfterWorldTaskHand(a);
                return;
            }
            ObserveAttackHand(a);
            ConfirmCeaseFireTakeover(a);
            if(!a.Body.dead)
            {
                ObserveMobility(a);
                a.Behavior.ObserveMovement(a.Body,a.Mobility);
            }
            if (a.Preferences.AutoTeleportEnabled) ObserveAutoTeleport(a);
            // A completed live update has recomputed effective accessories.
            // Inventory changes must not use the previous accessory result.
            if(!a.Body.dead)a.TileReachPending=false;
            AfterWorldTaskHand(a);
            ObserveClearAreaAttack(a);
            AfterFishingBody(a);
            UpdateCompanionFurniture(a);
            if(a.Body.dead && !a.Preferences.AutoRespawn){Publish(a);return;}
            // Native skip sets the timer to one. Do not reset the zero reached
            // by the next native UpdateDead, or a legally skipped death never ends.
            if(a.Body.dead && a.Body.respawnTimer>1 && a.Body.AllowsRespawnTimerSkip())a.Body.SkipRespawnTime();
            if(a.Body.dead && a.Body.respawnTimer<=0)
            {
                ReviveBody(a,false);
            }
            Publish(a);
        }
        internal void ObserveDeath(Actor a)
        {
            if(a.Closing)return;
            // Retirement clears the local order before death renews the
            // activation. Preserve follow intent without resubmitting work.
            bool wasConstructing = Constructing(a);
            PreserveExtractionGoalTiles(a);
            RetireTaskForBodyChange(a,"队友死亡，待执行动作已撤回。");
            RetireWorldHand(a);
            ReleaseTaskChestOpenForDeath(a);
            a.TaskLastFeet=null;
            a.TaskTiles=null;
            CancelCompanionItemOnce(a);
            if(a.PermanentDeathPending)
            {
                // Only the actual native terminal exit sets this marker. The
                // surviveHardcoreDeath life-loss exception never reaches it.
                CancelItemGestureForActor(a);CloseActor(a,"已永久死亡");return;
            }
            if(!a.Body.dead || a.DeathObserved)return;a.DeathObserved=true;
            a.Tool=null;
            a.Capture=null;
            a.LastCaptureThreat=null;
            pendingNurse.Remove(a.Profile.Id);
            a.AutoTeleport?.ResetObservation();
            a.AutoTeleportDelay=0;
            CancelItemGestureForActor(a);
            var following = (wasConstructing || a.Fishing != null) && !a.Preferences.Follow ? a.Profile.Behavior : null;
            if (following != null) following.Follow = true;
            EndFishingActivity(a, retire: true);
            SetAttackTarget(a,null);a.Combat.Reset();a.Behavior=new CompanionBehaviorHost();IdleAim(a);a.Body.controlUseItem=false;a.Status="等待复活";
            RetireProjectiles(a);
            CaptureActorState(a, following);a.TeamSavePending=false;
            long previous = a.Generation;
            // Renewal keeps this body reserved even while its death capture
            // is not yet saved. It is not admission for a second body.
            if (!profiles.TryRenewActivation(a.Profile, previous, out var next)) throw new InvalidOperationException("队友复活身份不可用。");
            a.Generation = next;
            // Only this same-body renewal can inherit an already submitted
            // fish receipt. Droppable sources were retired with the old life.
            var storage = a.FishingLine.Storage;
            if (storage?.Sent == true && storage.Activation == previous &&
                (a.Body.difficulty == 0 || a.Body.difficulty == 3) && ReferenceEquals(storage.Body, a.Body) &&
                ReferenceEquals(storage.Connection, a.Connection)) storage.Activation = next;
            RenewTaskChestReceiptAfterDeath(a,previous);
            RenewTaskCraftReceiptAfterDeath(a,previous);
            a.Mobility.Reset(next);
            // A legal death renews this same body's activation. Only its own
            // latest native team intent follows that transition, never a new
            // connection/actor that happens to reuse the player slot.
            if(a.TeamPending && a.TeamGeneration==previous && a.TeamSession==session && ReferenceEquals(a.TeamConnection,a.Connection))a.TeamGeneration=next;
        }
        internal bool AcceptItemPacket(Actor a,byte[] p)
        {
            if(p.Length<3)return false;int index=BitConverter.ToInt16(p,1);if(index<0 || index>=Main.maxItems)return false;
            if(p[0]==21 && p.Length>=11)return Observer(new Vector2(BitConverter.ToSingle(p,3),BitConverter.ToSingle(p,7)))==a;
            var item=Main.item[index];return item!=null && Observer(item.Center)==a;
        }
    }
}
