using System;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        internal bool DryBankStep(Player body, Vector2 from, Vector2 to, ref Rectangle clear)
        {
            int cells = AgilityCells;
            bool unsafeStep = CompanionFallSafety.HazardousSweep(body, from, to, true, ref clear, ref cells);
            AgilityCells = cells;
            return !unsafeStep;
        }
    }

    internal sealed partial class CompanionNavigator
    {
        // The graph can end on the lip above a distant work floor. A walk
        // beyond the ordinary horizon needs both a real receiving edge and
        // a survivable dry landing even if the hook never attaches.
        private struct BankApproach
        {
            internal Vector2 Target, Ledge;
            internal bool Rising, Slope;
            // A downward shot at an exposed slope can use its outer
            // quadrant to keep the cutting box off the bank behind it.
            // The actual latch and body pull still use the tile centre.
            internal Vector2 Aim => Slope ? Target + new Vector2(-Side * 4, 4) : Target;
            internal int Type, Side, Shot, Hold, Loss;
            internal uint Started;
            internal bool Active => Side != 0;
        }

        private BankApproach bankDrop;
        private bool checkedBank;

        private bool ApproachBank(Player body, CompanionMobilityState native, uint now,
            ref CompanionMobilityFrame frame)
        {
            var state = native.Observed;
            if (bankLanding.HasValue || !equipmentTravel || body.mount.Active || state.Wet || state.Pulley || state.DashActive ||
                body.gravDir != 1 || body.IsRidingTracks || body.stoned || body.noItems || body.cursed ||
                native.AwaitingEquipmentObservation || recovering || committed || Crossing || probe.Flying ||
                probe.climbShot != 0 || state.HandBusy || !body.releaseUseItem && bankDrop.Shot == 0) return false;
            if (!bankDrop.Active)
            {
                var anchor = workTravel?.BankAnchor;
                if (checkedBank || !supported || releaseSequence != 0 || body.velocity != Vector2.Zero || workTravel == null ||
                    program.Kind != CompanionStepSelector.Kind.Stand || Receiver != Landing.Surface ||
                    !anchor.HasValue && (QueryStatus != NavigationQueryStatus.NeedsMoreRegion &&
                        QueryStatus != NavigationQueryStatus.NoRouteInKnownGraph ||
                        lastGoal.Y - body.Bottom.Y <= 16 * CompanionFallSafety.MaxSafeDropRows(body) ||
                        HostCompanions.WorkReach(workTravel, body).IsEmpty) ||
                    Math.Abs(lastGoal.X - body.Center.X) < body.width ||
                    !CompanionMotionProbe.CanClimbPlatform(body, state) || native.Result == CompanionMobilityResult.Started ||
                    CompanionFallSafety.LandingLoss(body, body.position, body.fallStart) > 0) return false;
                checkedBank = true;
                // At an exact boundary the surface lies beyond the face.
                int side = Math.Sign(lastGoal.X - body.Center.X);
                int x = anchor?.X ?? (int)Math.Floor((lastGoal.X + side * .01f) / 16);
                int y = anchor?.Y ?? (int)Math.Round(lastGoal.Y / 16);
                if (Math.Abs(lastGoal.Y - y * 16) > 1 || CompanionRouteGrid.Classify(x, y) != CompanionRouteGrid.Solid ||
                    Main.tile[x, y].halfBrick()) return false;
                bool slope = Main.tile[x, y].slope() != 0;
                bool rise = lastGoal.Y < body.Bottom.Y;
                if (slope && (!anchor.HasValue || rise || Main.tile[x, y].slope() != (side < 0 ? 1 : 2))) return false;
                if (CompanionZoneMotion.AtFeet(body, lastGoal)) return false;
                var ledge = new Vector2(x * 16 + 8, y * 16 + 8);
                // A thick lip can hide its top brick from the rising shot.
                // Follow only its contiguous flat face within one body height.
                // Ray, pull and latch all use the live lower target; release
                // still has to land on the original upper surface.
                if (rise && anchor.HasValue)
                {
                    int top = y;
                    while ((y + 1 - top) * 16 <= body.height)
                    {
                        if (probe.AgilityCells >= 1024) return false;
                        probe.AgilityCells++;
                        var cell = CompanionRouteGrid.Classify(x, y + 1);
                        if (cell == CompanionRouteGrid.Unknown) return false;
                        if (cell != CompanionRouteGrid.Solid) break;
                        y++;
                        if (Main.tile[x, y].halfBrick() || Main.tile[x, y].slope() != 0) return false;
                    }
                }
                bankDrop = new BankApproach { Ledge = ledge, Target = new Vector2(x * 16 + 8, y * 16 + 8),
                    Type = state.HookType, Side = side, Started = now, Rising = rise, Slope = slope };
            }
            if (now - bankDrop.Started >= ReplanWindow || state.HookType != bankDrop.Type ||
                bankDrop.Loss >= body.statLife && !state.GrappleAttached) return false;
            if (bankDrop.Shot == 0)
            {
                var item = body.QuickGrapple_GetItemToUse();
                if (!CompanionMotionProbe.CanClimbPlatform(body, state) || item == null || item.IsAir ||
                    item.shoot != bankDrop.Type || item.shootSpeed <= 0) return false;
                bool fire = !supported && FlightTicks(body, state, body.Center, body.velocity, item.shootSpeed) > 0;
                if (supported || fire)
                {
                    if (!ForecastBank(body, state, item.shootSpeed) ||
                        supported && !workTravel.BankAnchor.HasValue && HostCompanions.DeferBank(workTravel, body)) return false;
                    if (supported) ClearProgram();
                }
                else if (bankDrop.Rising ? body.velocity.Y >= 0 : body.Center.Y >= bankDrop.Target.Y) return false;
                if (fire)
                {
                    frame.Activation = CompanionMovementActivation.Hook;
                    frame.WorldX = bankDrop.Aim.X;
                    frame.WorldY = bankDrop.Aim.Y;
                    frame.Sequence = bankDrop.Shot = ++sequence;
                }
                if (bankDrop.Rising) frame.Jump = !fire;
                else frame.Move = bankDrop.Side;
                return true;
            }

            // A miss, replacement or wrong catch immediately hands the body
            // back to normal fall rescue. Never jump on the shot receipt.
            if (native.Action != CompanionMovementActivation.Hook || native.Sequence != bankDrop.Shot ||
                native.Result == CompanionMobilityResult.Rejected || !native.LiveHook(body) || !native.SourceCurrent(body))
                return false;
            if (state.GrappleInFlight || native.Result == CompanionMobilityResult.Started)
            {
                if (now - native.Started < bankDrop.Hold) frame.Move = bankDrop.Side;
                return true;
            }
            if (native.Result != CompanionMobilityResult.Completed || !native.ReachedHookAnchor(body) ||
                native.Hook.Center.ToTileCoordinates() != bankDrop.Target.ToTileCoordinates() ||
                !native.OwnsAttachedHooks(body, out bool directional) || directional) return false;
            if (!body.releaseJump || body.velocity.LengthSquared() >= 4f) return true;
            CompanionMotionProbe.HookPull.At(body, body.Center, out _, out float vx, out float vy);
            if (!probe.PreviewRelease(body, state, new Vector2(vx, vy), false, true, true, null, bankDrop.Ledge))
                return false;
            probe.AcceptRelease();
            bankLanding = bankDrop.Ledge.ToTileCoordinates();
            frame.Activation = CompanionMovementActivation.ReleaseHook;
            frame.Move = bankDrop.Side;
            frame.Vertical = -1;
            frame.Sequence = releaseSequence = ++sequence;
            bankDrop = default;
            return true;
        }

        // Start the shot while the predicted latch is still at body height.
        // Account for the first projectile update and keep one stride of range.
        private int FlightTicks(Player body, CompanionMobilitySnapshot state, Vector2 center, Vector2 velocity, float speed)
        {
            var delta = bankDrop.Target - center;
            float distance = delta.Length();
            float time = distance / speed;
            // Launch a rising shot near the apex: the body should spend
            // about half the outbound time ascending, then coast down to
            // the verified shoulder-first approach on the opposite side.
            if (bankDrop.Rising)
                return distance <= state.HookRange - speed && velocity.Y < 0 &&
                    -velocity.Y <= (time - 1) * state.Gravity * .5f ? (int)Math.Ceiling(time) : 0;
            float height = delta.Y - velocity.Y * (time + 1);
            return velocity.Y > 0 && distance <= state.HookRange - speed && height >= 0 && height <= body.height
                ? (int)Math.Ceiling(time) : 0;
        }

        private bool ForecastBank(Player body, CompanionMobilitySnapshot state, float speed)
        {
            var shape = CompanionMotionBody.ForNavigator(body, state);
            var pose = MotionStart(body);
            var input = bankDrop.Rising ? new CompanionMotionInput(false, false, true, false, false) :
                new CompanionMotionInput(bankDrop.Side < 0, bankDrop.Side > 0, false, false, false);
            int flight = 0, elapsed = 0;
            bool left = !supported;
            Rectangle clear = default;
            for (int t = 0; t < CompanionFallSafety.SweepHorizon && probe.OverheadSteps < CompanionMotionProbe.OverheadBudget; t++)
            {
                probe.OverheadSteps++;
                var center = pose.Position + body.Size * .5f;
                if (left && flight == 0)
                {
                    flight = FlightTicks(body, state, center, pose.Velocity, speed);
                    if (flight > 0)
                    {
                        if (!probe.HookLane(body, center, state, bankDrop.Aim) ||
                            !probe.ClearHookLane(body, state.HookType, bankDrop.Aim, false, center)) return false;
                        // Accelerate for the first third, then coast. Check
                        // both the pull from the moving body and the missed
                        // shot all the way to an actual gravity-side contact.
                        bankDrop.Hold = bankDrop.Rising ? 0 : (flight + 2) / 3;
                    }
                }
                if (flight > 0)
                {
                    if (elapsed == flight && (!bankDrop.Rising && Math.Abs(center.Y - bankDrop.Target.Y) > body.height + Math.Abs(pose.Velocity.Y) ||
                        !probe.HookLane(body, center, state, bankDrop.Target) || !SafeBankPull(body, pose.Position)))
                        return false;
                    if (elapsed++ >= bankDrop.Hold) input = default;
                }
                var from = pose.Position;
                if (!CompanionMotionForecast.Step(shape, input, ref pose, out _, out bool ground) ||
                    CompanionZoneMotion.Enters(body, from, pose.Position) ||
                    !probe.DryBankStep(body, from, pose.Position, ref clear)) return false;
                if (ground && left)
                {
                    if (flight == 0 || elapsed <= flight ||
                        !CompanionNativeContact.Supported(body, pose.Position)) return false;
                    bankDrop.Loss = CompanionFallSafety.LandingLoss(body, pose.Position, pose.FallStart);
                    return bankDrop.Loss < body.statLife;
                }
                left |= !ground;
            }
            return false;
        }

        // The body has fallen while the projectile was in flight. Its
        // pull path and the hook ray are different, as is the floor on
        // a miss. Charge a conservative box around this short final pull.
        private bool SafeBankPull(Player body, Vector2 from)
        {
            var to = bankDrop.Target - body.Size * .5f;
            Rectangle clear = default;
            return probe.DryBankStep(body, from, to, ref clear);
        }
    }
}
