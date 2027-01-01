using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        internal static bool ClearTransfer(Vector2 from,Vector2 to,int width,int height) =>
            CompanionMobilityGeometry.TransportSpace(new Vector2(Math.Min(to.X,from.X)-width*.5f,from.Y-height),
                width+(int)Math.Ceiling(Math.Abs(to.X-from.X)),height) &&
            CompanionMobilityGeometry.TransportSpace(new Vector2(to.X-width*.5f,Math.Min(from.Y,to.Y)-height),
                width,height+(int)Math.Ceiling(Math.Abs(to.Y-from.Y)));

        // Direct air control travels horizontally before pressing Jump.
        // Empty space is not proof of a walkable run-up. Check native support
        // through the takeoff spot, leaving gaps and changes of elevation to
        // ordinary navigation. A rider already hovering needs no ground.
        internal static bool SupportedRunUp(Player body,float x)
#if DEBUG
        {
            int ignored=0;
            return ProbeRunUp(body,x,ref ignored);
        }

        private static bool ProbeRunUp(Player body,float x,ref int checks)
#endif
        {
            float delta=x-body.Bottom.X;
            int steps=Math.Max(1,(int)Math.Ceiling(Math.Abs(delta)/8));
            for (int i=0;i<=steps;i++)
            {
#if DEBUG
                checks++;
#endif
                if (!CompanionNativeContact.Supported(body,body.position+new Vector2(delta*i/steps,0))) return false;
            }
            return true;
        }

        // A finite source can launch a hand in a clear column. It can
        // never substitute for a permanent hover when holding or exiting.
        internal static CompanionMountChoice TransitMount(Player body,CompanionMobilitySnapshot state,float rise=0)
        {
            if (body.mount.Active || state.MountChoices == null || body.noItems || body.cursed) return default;
            CompanionMountChoice finite=default;
            foreach (var choice in state.MountChoices)
            {
                if (choice.Type == MountID.Drill || MountID.Sets.DontHoldItems[choice.Type] ||
                    choice.Type == MountID.Bat && body.dripping || !choice.SourceCurrent(body) ||
                    !CompanionMobilityGeometry.MountFits(body,choice.Type)) continue;
                bool unlimited=choice.Hover && choice.FlightTicks==CompanionMountChoice.UnboundedFlight;
                if (!unlimited)
                {
                    if (rise<=0 || !choice.CanFly || finite.Valid || !CompanionNativeContact.ObservedSupport(body)) continue;
                    var data=CompanionMobilityState.MountData(choice.Type);
                    if (data==null || !CanCoverRise(rise,data.jumpHeight,data.jumpSpeed,
                        CompanionMobilityState.FlightBudget(body,choice.Type,data))) continue;
                }
                using (CompanionCollisionScope.Save()) if (!body.mount.CanMount(choice.Type,body)) continue;
                if (unlimited) return choice;
                finite=choice;
            }
            return finite;
        }

        // Admit a transit through hand range. This never certifies a safe
        // stand or escape. Fuel, contacts and extra jumps are read again
        // during the climb, including after an equipment change.
        internal static bool TransitLift(Player body,CompanionMobilityState native,float rise)
        {
            var state=native.Observed;
            if (body.mount.Active)
                return !MountID.Sets.DontHoldItems[body.mount.Type] && (state.UnlimitedMountHover ||
                    state.MountFly && (state.MountFlightTime>0 || body.jump>0) &&
                    (state.MountFatigueMax<=0 || state.MountFatigue<state.MountFatigueMax));
            if (rise<=CompanionRouteGrid.JumpRise(state) || body.jump>0 ||
                CanFly(body,native) && WingLiftRows(state,state.WingTime,CompanionNativeContact.ObservedSupport(body))*16>=rise)
                return true;
            // A dry, open column supplies neither a hook anchor nor a
            // climbable wall. Those paths belong to ordinary navigation.
            state.HookRange=0;
            state.WallGrip=0;
            return (state.ExtraJumps!=0 || state.RocketAvailable) && ReachableHeight(state,rise);
        }

        // Propose an input for a receiver above or below the stance.
        // A clear horizontal leg at admission can be blocked by the very
        // next placement. Check both legs again with the actual hitbox.
        internal bool TryTransit(Player body, CompanionMobilityState native,
            Vector2 goal, bool requiresHover, ref MotionSuggestion frame)
        {
            var state = native.Observed;
            if (!state.Ready || native.AwaitingEquipmentObservation || state.Controlled || state.Wet ||
                state.Pulley || state.GrappleAttached || state.GrappleInFlight || body.gravDir != 1 ||
                state.DashActive || body.IsRidingTracks || native.Result == CompanionMobilityResult.Started) return false;
            var delta = goal - body.Bottom;
            var mount = requiresHover || delta.Y > 0 || -delta.Y > CompanionRouteGrid.JumpRise(state)
                ? TransitMount(body, state, requiresHover ? 0 : -delta.Y) : default;
            int width = mount.Valid ? mount.Width : body.width;
            int height = mount.Valid ? mount.Height : body.height;
            if (Math.Abs(delta.X) > 96 * 16 || Math.Abs(delta.Y) > 32 * 16) return false;
#if DEBUG
            // Upper bound for the two swept rectangles even on early rejection.
            // RunUpChecks counts only support queries made by the movement offer.
            TransitCells += ((width + (int)Math.Ceiling(Math.Abs(delta.X))) / 16 + 2) * (height / 16 + 2) +
                (width / 16 + 2) * ((height + (int)Math.Ceiling(Math.Abs(delta.Y))) / 16 + 2);
#endif
            if (!ClearTransfer(body.Bottom, goal, width, height)) return false;
            if (mount.Valid)
            {
                if (state.HandBusy) return false;
                frame.Activation = CompanionMovementActivation.QuickMount;
                frame.MountTypePlusOne = mount.Type + 1;
                frame.ItemSlot = mount.ItemSlot;
                frame.Sequence = transportSequence = leg.nextSequence;
                frame.ActionId = leg.nextAction;
                return true;
            }
            if (requiresHover && !state.UnlimitedMountHover ||
                !state.UnlimitedMountHover && (delta.Y > 0 || !TransitLift(body, native, -delta.Y))) return false;
            if (body.mount.Active && !state.UnlimitedMountHover)
            {
                if (!Ride(body, state, delta, Vector2.Zero, false, ref frame)) return false;
                if (frame.Activation != CompanionMovementActivation.None)
                    frame.Sequence = transportSequence = leg.nextSequence;
            }
            else
            {
                if (leg.supported && !body.mount.Active && Math.Abs(delta.X) > 6)
                {
#if DEBUG
                    if (!ProbeRunUp(body, goal.X, ref RunUpChecks)) return false;
#else
                    if (!SupportedRunUp(body, goal.X)) return false;
#endif
                }
                float drift = CompanionStepSelector.RestDrift(body.velocity.X, body.runSlowdown);
                if (Math.Abs(delta.X - drift) > 1) frame.Move = Math.Sign(delta.X - drift);
                if (Math.Abs(delta.X) <= 6)
                {
                    if (body.mount.Active && state.UnlimitedMountHover)
                    {
                        frame.Vertical = HoverPursuit(body, delta.Y, 0);
                        if (frame.Vertical == 0 && Math.Abs(body.velocity.Y) < .01f && Math.Abs(delta.Y) > 1)
                            frame.Vertical = Math.Sign(delta.Y);
                        if (leg.supported && frame.Vertical < 0 && !body.releaseUp) frame.Jump = state.ReleaseJump;
                    }
                    else if (delta.Y < -1)
                        frame.Jump = leg.supported ? state.ReleaseJump : body.jump > 0 ||
                            CanFly(body, native) && state.WingTime > 0 || ContinueAscent(body, state);
                }
            }
            frame.ActionId = leg.nextAction;
            return true;
        }
    }
}
