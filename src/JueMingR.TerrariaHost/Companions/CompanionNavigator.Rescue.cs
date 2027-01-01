using System;
using JueMingR.Features.Companions;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private uint? lastReleaseProbe, retryHookAt;
        private int releaseSequence;
        private bool hookControl;
        private Point? bankLanding;

        private void ResetRescue()
        {
            hookControl = false;
            bankLanding = null;
            releaseSequence = probe.releaseFrame = probe.releaseLength = 0;
            lastReleaseProbe = retryHookAt = null;
            probe.releaseMissing = null;
        }

        private bool RetainBody(Player body, CompanionMobilityState native)
        {
            if (native.Generation != generation || !body.active || body.dead) return false;
            var state = native.Observed;
            if (!state.Ready || state.Controlled || body.CCed || !CompanionZones.Current.Ready ||
                state.GrappleInFlight || state.GrappleAttached || native.Result == CompanionMobilityResult.Started ||
                native.AwaitingEquipmentObservation || awaitingCell.HasValue ||
                !CompanionNativeContact.Footprint(body.width, body.height, body.position, body.velocity)) return true;
            return !(supported && Math.Abs(body.velocity.Y) <= .1f ||
                CompanionMobilityGeometry.StableHoverNear(body, body.Bottom, true));
        }

        // Follow, work and fishing can offer a hold. The receiver never
        // bypasses an unobserved use, a pending rescue or a committed jump.
        private bool Handoff(Player body, CompanionMobilityState native, bool urgent, bool hold,
            HostCompanions.TaskTravel work, uint now, ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            bool attached = state.GrappleAttached || state.GrappleInFlight;
            bool pending = state.GrappleInFlight || native.Result == CompanionMobilityResult.Started ||
                native.AwaitingEquipmentObservation;
            bool activeShot = attached && probe.overhead.Active && equipmentTravel && probe.overheadShot > 0 &&
                probe.overhead.Release == 0 && native.Action == CompanionMovementActivation.Hook &&
                native.Sequence == probe.overheadShot && native.Result != CompanionMobilityResult.Rejected &&
                native.LiveHook(body) && native.SourceCurrent(body) && !native.AwaitingEquipmentObservation;
            bool available = !urgent && !committed && !recovering && !pending && !delivered && !localIssued;
            if (available && attached && (!activeShot || probe.overhead.Side == 0))
            {
                var hand = HostCompanions.ReceiveConstructionHook(body, native, hookReceipt);
                if (hand != HostCompanions.HookWork.None)
                {
                    if (hand == HostCompanions.HookWork.Settling)
                    {
                        if (activeShot) probe.overhead.Issued = now;
                        TemporaryControl = true;
                    }
                    else if (Crossing)
                    {
                        // The original projectile now belongs to this exact
                        // work, which must renew the same binding for each use.
                        probe.overhead.Active = false;
                        EndCrossing();
                    }
                    return true;
                }
            }
            if (hookReceipt.Bound) hookReceipt.Reset();
            if (urgent && ascent.Active) ascent.Pause();
            if ((!activeShot || urgent) && HandleRescue(body, native, now, ref frame))
            {
                if (Crossing) EndCrossing();
                probe.StopFlight();
                probe.passage = 0;
                return true;
            }
            // Touchdown and its Hurt update may be separated. Do not spend
            // the same life twice or move a hand before loss is accounted for.
            if (supported && (native.AwaitingEquipmentObservation ||
                CompanionFallSafety.LandingLoss(body, body.position, body.fallStart) > 0))
            {
                if (Crossing) EndCrossing();
                probe.StopFlight();
                ClearProgram();
                frame.Status = "停留";
                return true;
            }
            // An unfinished airborne program can outlive its forecast.
            // Keep a proven landing and higher-priority controls intact.
            if ((HoldingConstruction || work != null) && !urgent && !pending && !attached && !CrossingLocked &&
                !supported && (!committed || !program.Landed) && state.WingTime > 0 &&
                CompanionMotionProbe.CanFly(body, native) && probe.BrakeAboveLava(body, hold, out var brake))
            {
                // Only the navigator commits the suggestion. A hand hold
                // keeps its horizontal input even when the wings must brake.
                frame.Jump = brake.Jump;
                if (!hold)
                {
                    frame.Move = brake.Move;
                    Interrupt();
                }
                GuardBoundary(body, ref frame);
                return true;
            }
            if (!hold || attached || CrossingLocked) return false;
            // A receiver can take the current pose in mid-air, before rest
            // (for example a tool already in reach during a ballistic arc).
            // Retain mandatory steering and unresolved receipts. The hand is
            // still subject to its own live range, target and source checks.
            if (!available)
            {
                if (!recovering || urgent || pending || committed || delivered || localIssued ||
                    awaitingCell.HasValue || missingContact.HasValue || state.Wet || state.Pulley ||
                    !supported && CompanionFallSafety.NeedsRescue(body, state, out _)) return false;
                recovering = TemporaryControl = false;
            }
            if (Crossing) EndCrossing();
            frame.Status = "停留";
            if (work?.WalkingHand != null)
                frame.Move = HostCompanions.WalkingHandInput(body, native, work.WalkingHand);
            else if (work != null && work.FootingShift != 0)
                frame.Move = HostCompanions.FootingShiftInput(body, native, work);
            else if (StopAtWorkEdge(body,state,work))
                frame.Move = -Math.Sign(body.velocity.X);
            // Edge braking still takes precedence over a moving pick.
            else if (available && supported && HoldingConstruction && work?.LocalHold==true && !work.Temporary)
                frame.Move = HostCompanions.WalkingPickInput(body,native,work);
            if (work != null && body.mount.Active && state.UnlimitedMountHover)
            {
                if (Math.Abs(body.velocity.X) > body.runSlowdown) frame.Move = -Math.Sign(body.velocity.X);
                if (Math.Abs(body.velocity.Y) > CompanionNativeContact.HoverAcceleration(body))
                    frame.Vertical = -Math.Sign(body.velocity.Y);
            }
            GuardBoundary(body, ref frame);
            return true;
        }

        // A received hand over an open edge may still carry a running
        // jump. Countersteer only if coasting would pass the edge and
        // a full forecast of the stop proves a safe touchdown inside.
        // This borrows the same release horizon and per-frame allowance.
        private bool StopAtWorkEdge(Player body,CompanionMobilitySnapshot state,HostCompanions.TaskTravel work)
        {
            if (body.mount.Active || body.gravDir!=1 || state.Wet || state.Pulley ||
                state.DashActive || body.stoned || body.IsRidingTracks || body.shimmering ||
                body.grappling[0]>=0 || body.velocity.Y<0 || Math.Abs(body.velocity.X)<1 ||
                body.runSlowdown<=0 || missingContact.HasValue || awaitingCell.HasValue) return false;
            int side=Math.Sign(body.velocity.X);
            float edge=0;
            bool placement=false,building=false,checkOverlap=false;
            bool boundary=HoldingConstruction && HostCompanions.NearWorkEdge(work,body,out edge,out placement,out building);
            Vector2 landing=body.Bottom;
            if (boundary)
            {
                if (side*(edge-body.Bottom.X)>body.width+Math.Abs(body.velocity.X)*24) return false;
            }
            else
            {
                // A narrow stand inside the site has the same issue.
                // Check only the actual receiver of this jump, or the
                // footing reached just as the hand released the trip.
                if (work!=null && (work.Temporary || work.AirWork || work.LiftWindow ||
                    work.HookFace.HasValue || work.FootingShift!=0 || work.WalkingHand!=null)) return false;
                if (!supported)
                {
                    if (!committed || !program.Landed || program.Predicted==null) return false;
                    landing=program.Predicted[program.Length]+new Vector2(body.width*.5f,body.height);
                }
                // A hand that opens in mid-jump remembers the airborne
                // interaction point, not the destination of the arc.
                // Preserve braking on the actual placed deck or a
                // requested landing. Other airborne holds keep the arc.
                if (HoldingConstruction && !supported && !placement &&
                    (work==null || work.LocalHold && Vector2.DistanceSquared(landing,work.Feet)>body.width*body.width))
                {
                    // A falling builder can drift over the landing after
                    // raising the tool. Test the next actual braking step
                    // against its horizontal span, then prove the whole
                    // stop on this deck before changing any input.
                    if (!building) return false;
                    checkOverlap=true;
                }
                if (!HoldingConstruction && (work==null || supported ||
                    Vector2.DistanceSquared(landing,work.Feet)>body.width*body.width)) return false;
                var slide=body.velocity.X*Math.Abs(body.velocity.X)/(2*body.runSlowdown);
                if (Math.Abs(landing.X-body.Bottom.X)>body.width+Math.Abs(slide)*2 ||
                    !CompanionNativeContact.TryMove(body,CompanionNativeContact.TopLeft(body,landing)+new Vector2(slide,0),
                        new Vector2(0,16),CompanionNativeContact.PlatformContact.Geometry(true),false,out var beyond) ||
                    beyond.Ground) return false;
            }
            var shape=CompanionMotionBody.ForNavigator(body,state);
            var pose=new CompanionMotionState { Position=body.position,Velocity=body.velocity,
                StairFall=body.stairFall,Jump=body.jump,FallStart=body.fallStart,ReleaseJump=body.releaseJump };
            for (int i=0;i<CompanionMotionProbe.ReleaseHorizon && probe.OverheadSteps<CompanionMotionProbe.OverheadBudget;i++)
            {
                var from=pose.Position;
                bool brake=side*pose.Velocity.X>body.runSlowdown;
                var input=new CompanionMotionInput(brake && side>0,brake && side<0,false,false,false);
                probe.OverheadSteps++;
                if (!CompanionMotionForecast.TryStep(shape,input,ref pose,out _,out bool floor,out _) ||
                    checkOverlap && i==0 && Math.Abs(pose.Position.X+body.width*.5f-landing.X)>=body.width ||
                    probe.Hazard(body,pose.Position) || CompanionZoneMotion.Enters(body,from,pose.Position) ||
                    (boundary ? side*(edge-pose.Position.X-body.width*.5f)<0 :
                        pose.Position.Y+body.height>landing.Y+1)) return false;
                if (!floor) continue;
                if (SmartFallDecision.Risk(pose.Position.Y,body.fallStart,1f,body.extraFall,0,1f,
                    body.stoned,SmartFallCapabilities.FallImmune(body),false,1f)) return false;
                if (Math.Abs(pose.Velocity.X)<=.01f)
                    return boundary ? side*(edge-body.Bottom.X)<Math.Abs(body.velocity.X)*(i+1)+body.width*.5f :
                        Math.Abs(pose.Position.X+body.width*.5f-landing.X)<=body.width &&
                        Math.Abs(pose.Position.Y+body.height-landing.Y)<=1;
            }
            return false;
        }

        // 到位请求只允许缩短空中行走的方向保持。跳跃、下穿和已从地面
        // 走出边缘的步骤仍按原计划接地。不能证明在原落脚处能停就继续推。
        private int HoldAxis(Player body, CompanionMobilitySnapshot state, int axis)
        {
            if (StopAtWorkEdge(body,state,workTravel)) return -Math.Sign(body.velocity.X);
            if (!HoldingPosition || axis == 0 || !committed || walkedOff || body.velocity.Y <= 0 ||
                program.Kind != CompanionStepSelector.Kind.Walk || !program.Landed ||
                awaitingCell.HasValue || missingContact.HasValue) return axis;
            var landing = program.Predicted[program.Length] + new Vector2(body.width * .5f, body.height);
            if (LandingInput(body, state, landing, release: true) != 0) return axis;
            // 只收回过时的预测线。下一拍仍从实测位置验算，接地由 Observe 确认，
            // 未交付不推进程序，原预计时限内未接地则由普通选步重算。
            retiredForecast = true;
            return 0;
        }

        // null 表示未证实，0 是松开方向键。交接和空中减速共用落点、制动和危险检查，
        // 同一份预算必须覆盖首次接触到彻底停住的整段。
        private int? LandingInput(Player body, CompanionMobilitySnapshot state, Vector2 goal, bool release)
        {
            float landing = float.NaN;
            if(supported || body.mount.Active || body.gravDir!=1 || state.Wet || state.Pulley ||
                state.DashActive || body.stoned || body.IsRidingTracks || body.shimmering ||
                body.grappling[0]>=0 || body.runSlowdown<=0)return default;
            int side=release ? 0 : Math.Sign(goal.X-body.Bottom.X);
            if(!release && (side==0 || side*body.velocity.X<=0))return default;
            var shape=CompanionMotionBody.ForNavigator(body,state);
            var pose=new CompanionMotionState{Position=body.position,Velocity=body.velocity,StairFall=body.stairFall,
                Jump=body.jump,FallStart=body.fallStart,ReleaseJump=body.releaseJump};
            float high=Math.Min(body.fallStart*16,body.position.Y);
            bool arrived=false;float touchY=float.NaN;
            for(int i=0;i<CompanionMotionProbe.ReleaseHorizon && probe.OverheadSteps<CompanionMotionProbe.OverheadBudget;i++)
            {
                var from=pose.Position;
                var input=new CompanionMotionInput(!arrived && side<0,!arrived && side>0,false,false,false);
                probe.OverheadSteps++;
                if(!CompanionMotionForecast.TryStep(shape,input,ref pose,out _,out bool ground,out _) ||
                    probe.Hazard(body,pose.Position) || CompanionZoneMotion.Enters(body,from,pose.Position))return default;
                high=Math.Min(high,pose.Position.Y);
                if(!arrived && !ground)
                {
                    if(pose.Velocity.Y>=0 && pose.Position.Y+body.height>goal.Y+1)return default;
                    continue;
                }
                if(!ground || Math.Abs(pose.Position.Y+body.height-goal.Y)>1 ||
                    !CompanionNativeContact.TryMove(body,pose.Position,Vector2.UnitY,
                        CompanionNativeContact.PlatformContact.Geometry(true),false,out var floor) ||
                    !floor.Ground)return default;
                if(!arrived)
                {
                    if(SmartFallDecision.Risk(pose.Position.Y,(int)(high/16),1f,body.extraFall,0,1f,
                        body.stoned,SmartFallCapabilities.FallImmune(body),false,1f))return default;
                    landing=pose.Position.X+body.width*.5f;
                    touchY=pose.Position.Y+body.height; arrived=true;
                }
                if(Math.Abs(pose.Velocity.X)<=.01f)
                {
                    if(release) return Math.Abs(pose.Position.X+body.width*.5f-goal.X)<=body.width ? 0 : (int?)null;
                    return CompanionMovementPrediction.CoastAxis(body.Bottom.X,body.velocity.X,goal.X,goal.Y,landing,touchY,
                        pose.Position.X+body.width*.5f,pose.Position.Y+body.height,pose.Velocity.X);
                }
            }
            return default;
        }


        private bool HandleRescue(Player body, CompanionMobilityState native, uint now, ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            if (state.GrappleInFlight || state.GrappleAttached)
            {
                Interrupt();
                hookControl = true;
                frame.Status = "防摔中";
                bankLanding = null;
                probe.releaseFrame = 0;
                // A projectile may still miss or retract. No second shot,
                // normal jump or task movement while the hook owns the body.
                if (state.GrappleInFlight || native.Result == CompanionMobilityResult.Started ||
                    native.AwaitingEquipmentObservation || !body.releaseJump ||
                    !native.OwnsAttachedHooks(body, out bool directional)) return true;

                // A dangerous shaft is not an invitation to let go. Recheck
                // on section receipt or at a bounded cadence for terrain edits.
                if (lastReleaseProbe.HasValue && now - lastReleaseProbe.Value < 8 &&
                    (!probe.releaseMissing.HasValue || !CompanionMobilityGeometry.Known(probe.releaseMissing.Value.X, probe.releaseMissing.Value.Y)))
                {
                    awaitingCell = probe.releaseMissing;
                    return true;
                }
                lastReleaseProbe = now;
                probe.releaseMissing = null;
                bool safe;
                if (CompanionMotionProbe.HookPull.At == null)
                {
                    // A different game ABI can disable the airborne preview
                    // without taking away the original grounded Jump release.
                    probe.releaseLength = 0;
                    probe.releaseDown = false;
                    safe = supported && body.velocity.LengthSquared() < 4f;
                }
                else
                {
                    CompanionMotionProbe.HookPull.At(body, body.Center, out _, out float x, out float y);
                    var pull = new Vector2(x, y);
                    // First try neutral landing without the low-speed bounce.
                    // Jump alone can keep a platform that Down would pass through.
                    safe = !directional && probe.SafeRelease(body, state, pull, true, supportX: releaseSupportX) ||
                        probe.SafeRelease(body, state, pull, false, supportX: releaseSupportX);
                    if (safe) probe.AcceptRelease();
                }
                if (safe)
                {
                    frame.Activation = CompanionMovementActivation.ReleaseHook;
                    frame.Drop = probe.releaseDown;
                    frame.Sequence = releaseSequence = ++sequence;
                    lastReleaseProbe = null;
                    probe.releaseMissing = null;
                }
                else awaitingCell = probe.releaseMissing;
                return true;
            }

            // A command alone is not a release. Only a matching receipt and
            // first real post-release position admit the short descent. If a
            // tile, collision or teleport changes it, re-evaluate this body.
            if (releaseSequence != 0 && native.Action == CompanionMovementActivation.ReleaseHook &&
                native.Sequence == releaseSequence && native.Result == CompanionMobilityResult.Completed &&
                !supported && !native.AwaitingEquipmentObservation && probe.HasRelease &&
                Vector2.DistanceSquared(body.position, probe.ReleasePoint(probe.releaseFrame)) <= Deviation * Deviation)
            {
                // During a bank's neutral tail the hand may act in the air.
                // The saved destination remains reserved against removal
                // and a new travel offer cannot steer us off that surface.
                if (!bankLanding.HasValue || probe.releaseFrame < probe.releaseHold)
                {
                    Interrupt();
                    hookControl = true;
                }
                frame.Move = probe.releaseFrame++ < probe.releaseHold ? probe.releaseDirection : 0;
                frame.Jump = bankLanding.HasValue && frame.Move != 0 && body.jump > 0;
                GuardBoundary(body, ref frame);
                if (awaitingCell.HasValue) ResetRescue();
                return true;
            }
            if (releaseSequence != 0 || lastReleaseProbe.HasValue) ResetRescue();
            // Player.Update excludes real wings from ordinary fall damage.
            // Projecting a fast horizontal hover beyond a ledge can miss
            // every floor. That alone cannot justify interrupting this lift.
            // Keep actual hooks, stone and equipment transitions observable.
            if (probe.Flying && body.hasWings && !body.stoned && CompanionMotionProbe.CanFly(body, native)) return false;
            bool retry = retryHookAt == now && body.releaseUseItem && !state.HandBusy && !body.noItems && !body.cursed;
            if (supported || native.AwaitingEquipmentObservation || state.Wet && !state.Shimmer ||
                body.velocity.Y * body.gravDir <= 0f || !retry && now - lastRescue < RescueCooldown ||
                !CompanionFallSafety.NeedsRescue(body, state, out bool fatal)) return false;
            TryRescue(body, state, ref frame, fatal);
            if (!frame.EmergencyHand && !frame.Jump) return false;
            hookControl = frame.EmergencyHand;
            Interrupt();
            GuardBoundary(body, ref frame);
            return true;
        }
    }
}
