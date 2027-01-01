using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private uint nextConstruction;
        private int stepSequence, stepSide, stepFloor;
        private Point stepTile;
        private Vector2 stepGoal;
        internal bool ReturningFromSite, TemporaryStepSpent;

        // During a committed jump, hand range may open well before
        // touchdown. A solid in the remaining body sweep can turn the
        // reserved landing into a fall even when it misses today's pose.
        internal bool CrossesPlacement(Player body,Rectangle block)
        {
            if (!committed || !program.Landed || program.Predicted==null || supported) return false;
            return CompanionStepSelector.CrossesPlacement(body,block,program.Predicted,programFrame,program.Length);
        }

        private bool FollowStep(Player body, CompanionMobilityState native, Vector2 goal, ref CompanionMobilityFrame frame)
        {
            if (stepSequence == 0) return false;
            if (native.Sequence != stepSequence || native.Action != CompanionMovementActivation.PlaceStep ||
                Vector2.DistanceSquared(goal, stepGoal) > GoalShift * GoalShift || native.Result == CompanionMobilityResult.Rejected ||
                native.Result == CompanionMobilityResult.Deferred || Main.GameUpdateCount - native.Started > 120 ||
                TemporaryControl || leavingZone || body.mount.Active || body.gravDir != 1 || body.wet || body.pulley ||
                body.grappling[0] >= 0 || CompanionZones.Current.ForbidBuild)
            { stepSequence = 0; return false; }

            // A client sees its prediction before the primary world stream.
            // Do not steer onto a predicted foothold while waiting for the echo.
            if (native.Result == CompanionMobilityResult.Started) return true;
            var point = native.Target.ToTileCoordinates();
            if (native.Result != CompanionMobilityResult.Completed || native.ConstructionTile == TileID.Rope ||
                supported && body.Bottom.Y <= point.Y * 16 + 1 ||
                !CompanionNativeContact.Loaded(point.X, point.Y) || !Main.tile[point.X,point.Y].nactive() ||
                Main.tile[point.X,point.Y].type != native.ConstructionTile || body.Bottom.Y > stepFloor * 16 + 1)
            { stepSequence = 0; return false; }

            // A solid ledge cannot be jumped through like a platform. Clear
            // the projecting edge with the actual body, then steer back into
            // the wall as the head passes the lip. No velocity edits.
            float outside = (native.Target.X - body.Center.X) * stepSide - 8 - body.width * .5f;
            bool back = supported && native.ConstructionTile != TileID.Platforms &&
                outside < Math.Max(1, body.velocity.X * stepSide + 1);
            frame.Move = back ? -stepSide : stepSide;
            frame.Jump = !back && (supported ? body.releaseJump : body.jump > 0);
            frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
            return true;
        }

        internal int ConstructionCells { get; private set; }

        // A task may require a sustained hover or just a pass through
        // hand range. The receiver does not grant an equipment edge.
        internal enum Landing { Surface, Transit, Hover, Hook }
        internal Landing Receiver { private get; set; }

        private HostCompanions.TaskTravel workTravel;
        private Guid workControl;
        private long workStart;
        private uint? workObserved;
        private bool lostPassage, awaitingStep, declinedReceiver, refusedContact, emptyPrefix;

        // A work order can replace one trip with another at identical feet.
        // Expose only the last post-Update observation for this exact request.
        // Several consumers may read it. Only a new sequence can renew travel.
        internal bool ReadWorkTravel(HostCompanions.TaskTravel travel, out CompanionNavigationProgress progress)
        {
            progress = default;
            if (travel == null || travel.LocalHold || travel.FollowOwner || !ReferenceEquals(workTravel, travel) ||
                !hasGoal || travel.Feet != lastGoal || travel.Control != workControl ||
                !workObserved.HasValue || Main.GameUpdateCount - workObserved.Value > 1) return false;
            var receipt = ReadTaskProgress(lastGoal);
            var scope = receipt.Scope;
            if (receipt.Waiting == CompanionNavigationWait.None && scope == CompanionNavigationFailureScope.None &&
                (lostPassage || receipt.QueryStatus == NavigationQueryStatus.NoRouteInKnownGraph))
                scope = CompanionNavigationFailureScope.Route;
            // A fresh coarse prefix cannot keep an unusable stand alive.
            // The worker may also return a zero-length prefix at a wall.
            // Only release this offer, never declare a whole region sealed.
            if (receipt.Waiting == CompanionNavigationWait.None && !ActionCommitted &&
                (refusedContact || supported && (declinedReceiver ||
                // Neither the local takeoff retry nor the fresh path has
                // a usable departure. Do not wait for an idle path timeout.
                retreatUsed && routeJobId < 0 && route == null && routeSide == 0 &&
                program.Kind == CompanionStepSelector.Kind.Stand && program.Length > 0 &&
                (emptyPrefix || receipt.QueryStatus == NavigationQueryStatus.NoRouteInKnownGraph ||
                    receipt.QueryStatus == NavigationQueryStatus.NeedsMoreRegion) ||
                NoProgressFrames >= RouteAbandonFrames && routeJobId < 0 &&
                (receipt.QueryStatus == NavigationQueryStatus.ReadyPrefix && routeLostAt > 0 ||
                    receipt.QueryStatus == NavigationQueryStatus.NeedsMoreRegion && routeSide == 0 &&
                        Main.GameUpdateCount - lastRouteRequest >= RouteCooldown ||
                    receipt.QueryStatus == NavigationQueryStatus.Idle && replans > 0) &&
                program.Kind == CompanionStepSelector.Kind.Stand && program.Length > 0)))
                scope = CompanionNavigationFailureScope.Standpoint;
            // A failed walk is exactly what enables the legal return step.
            // Preserve the native placement and follow-through before
            // releasing this destination back to the order.
            if (ReturningFromSite && (awaitingStep || stepSequence != 0) &&
                scope == CompanionNavigationFailureScope.Standpoint)
                scope = CompanionNavigationFailureScope.Route;
            progress = new CompanionNavigationProgress(receipt.QueryStatus, scope, receipt.Waiting, lastGoal,
                receipt.Revision, receipt.ProgressSequence - workStart, workStart);
            return true;
        }

        // A travel deadline can fall between takeoff and landing. Wait
        // only for an already delivered jump. A fresh program cannot buy
        // another extension, even when its first frame is also airborne.
        internal bool LandingJump(HostCompanions.TaskTravel travel, uint overrun) =>
            travel != null && workTravel == travel && committed && !supported && overrun < RouteAbandonFrames &&
            programFrame > overrun && program.JumpHold > 0;

        // The landing observer clears the program. Offer the actual foot
        // of a delivered ground jump before its later airborne steering.
        internal Vector2? WorkJumpStart(int direction) =>
            committed && !supported && deliveredInput != 0 && program.Direction == direction &&
            (program.Kind == CompanionStepSelector.Kind.JumpShort || program.Kind == CompanionStepSelector.Kind.JumpFull) &&
            departureFeet.Y == lastSupportedFeetY ? departureFeet : (Vector2?)null;

        internal bool BackAtProgressStep(Vector2 feet) =>
            supported && !ActionCommitted && hasProgressFeet && Math.Abs(feet.Y - progressFeet.Y) <= 1 &&
            Math.Abs(feet.X - progressFeet.X) <= bodyWidth;

        // Only a delivered, unrouted start. Keep active routes,
        // pending searches, committed actions and anchors intact.
        internal int? UnroutedStart(bool high)
        {
            if (!supported || ActionCommitted || ReservedHook!=null || route!=null ||
                routeJobId>=0 || replans==0 || program.Length==0) return null;
            if (program.Kind==CompanionStepSelector.Kind.Stand && !attempted &&
                (QueryStatus==NavigationQueryStatus.NeedsMoreRegion || high &&
                    (QueryStatus==NavigationQueryStatus.Idle || QueryStatus==NavigationQueryStatus.NoRouteInKnownGraph)))
                return 0;
            return high && program.Kind==CompanionStepSelector.Kind.Walk && deliveredInput!=0 &&
                QueryStatus==NavigationQueryStatus.NeedsMoreRegion ? program.Direction : (int?)null;
        }

        // Reuse the navigator's native capability comparison. Equipping a
        // hook or changing mount options must reopen a failed approach.
        internal (int Mode,CompanionMountChoice[] Mounts) ConstructionMode => (capability,observedMounts);

        // Clearance planning can use already available lift. Boarding a
        // different mount and reaching the stand remain navigation actions.
        internal static int ConstructionRise(Player body,CompanionMobilityState native)
        {
            var state = native.Observed;
            int jump = (int)(CompanionRouteGrid.JumpRise(state)/16);
            if (!state.Ready || native.AwaitingEquipmentObservation || state.Controlled || state.Wet ||
                state.Pulley || state.GrappleAttached || state.GrappleInFlight) return 0;
            if (body.mount.Active && state.UnlimitedMountHover) return CompanionMotionProbe.ExitRows;
            return CompanionMotionProbe.CanFly(body,native) ? Math.Max(jump,CompanionMotionProbe.WingLiftRows(state,state.WingTime,grounded:true)) : jump;
        }

        // A known bank outside the work area can replace an old foothold
        // only with a usable lift and both legs clear for that actual shape.
        // Never infer fuel from a later landing or treat unknown space as air.
        internal bool DirectBankFlight(Player body, CompanionMobilityState native, Vector2 bank)
        {
            var state = native.Observed;
            var delta = bank - body.Bottom;
            if (!state.Ready || native.AwaitingEquipmentObservation || body.gravDir != 1 || state.Wet ||
                state.Controlled || state.Pulley || state.GrappleAttached || state.GrappleInFlight ||
                delta.Y > 0 || -delta.Y > CompanionMotionProbe.ExitRows * 16 || Math.Abs(delta.X) > CompanionMotionProbe.ExitRows * 16 ||
                !CompanionMotionProbe.FootingAfterDismount(body,bank)) return false;
            bool Clear(int width, int height)
            {
                var turn = new Vector2(body.Bottom.X - width * .5f, bank.Y - height);
                return CompanionMobilityGeometry.TransportSpace(turn,width,height + (int)Math.Ceiling(-delta.Y)) &&
                    CompanionMobilityGeometry.TransportSpace(turn + new Vector2(Math.Min(0,delta.X),0),
                        width + (int)Math.Ceiling(Math.Abs(delta.X)),height);
            }
            if (CompanionMotionProbe.CanFly(body,native) && state.WingTime > 0 &&
                CompanionMotionProbe.WingLiftRows(state,state.WingTime,grounded:true) * 16 >= -delta.Y && Clear(body.width,body.height))
                return true;
            if (body.mount.Active) return state.UnlimitedMountHover && Clear(body.width,body.height);
            if (state.MountChoices == null || body.noItems || body.cursed) return false;
            foreach (var choice in state.MountChoices)
            {
                if (!choice.Hover || choice.FlightTicks != CompanionMountChoice.UnboundedFlight ||
                    choice.Type == MountID.Drill || choice.Type == MountID.Bat && body.dripping ||
                    !choice.SourceCurrent(body) || !CompanionMobilityGeometry.MountFits(body,choice.Type) ||
                    !Clear(choice.Width,choice.Height)) continue;
                using (CompanionCollisionScope.Save()) if (body.mount.CanMount(choice.Type,body)) return true;
            }
            return false;
        }

        // Ordinary follow and a red order's final retreat can share the
        // local cliff proof. The latter must leave a recoverable foothold,
        // never a rope, and cannot repeat after spending it.
        private bool TryConstruction(Player body, CompanionMobilityState native, Vector2 goal, ref CompanionMobilityFrame frame)
        {
            ConstructionCells = 0;
            var state = native.Observed;
            uint now = Main.GameUpdateCount;
            awaitingStep = ReturningFromSite && !TemporaryStepSpent && state.StepSlotPlusOne != 0 &&
                (QueryStatus == NavigationQueryStatus.NoRouteInKnownGraph && now - lastRouteRequest < RouteCooldown ||
                 QueryStatus == NavigationQueryStatus.NeedsMoreRegion && now - lastRouteRequest < RouteAbandonFrames);
            if (CompanionZones.Current.ForbidBuild || ReturningFromSite && (TemporaryStepSpent || state.StepSlotPlusOne == 0) ||
                state.StepSlotPlusOne == 0 && state.RopeSlotPlusOne == 0 ||
                committed || !supported || probe.Flying || leavingZone || TemporaryControl ||
                ownerAirFrames != 0 || body.mount.Active || state.Pulley || state.Wet || state.HandBusy || state.DashActive ||
                body.gravDir != 1f || body.noItems || body.cursed || body.Size != body.DefaultSize ||
                state.GrappleAttached || state.GrappleInFlight || native.AwaitingEquipmentObservation ||
                native.Result == CompanionMobilityResult.Started ||
                QueryStatus != NavigationQueryStatus.NoRouteInKnownGraph &&
                !(QueryStatus == NavigationQueryStatus.NeedsMoreRegion && now - lastRouteRequest >= RouteAbandonFrames) ||
                Vector2.DistanceSquared(goal, requestGoal) > GoalShift * GoalShift ||
                now - lastRouteRequest < RouteCooldown || nextConstruction != 0 && unchecked((int)(now - nextConstruction)) < 0)
                return false;

            var feet = body.Bottom;
            int floor = (int)Math.Round(feet.Y / 16f), top = (int)Math.Round(goal.Y / 16f);
            int side = Math.Sign(goal.X - feet.X);
            int rise = floor - top;
            float jump = CompanionRouteGrid.JumpRise(state);
            // Vanilla can step up the last tile. Require clearance to land
            // on both halves, and never place for a reachable ordinary hop.
            // A grip leaves the feet up to four tiles below a single rope
            // link. Its native extra reach lets us aim above a solid step.
            bool CanReach(int firstRise) => Math.Max(firstRise, rise - firstRise) * 16 <= jump - 6;
            int ropeHeight = Math.Min(8, rise);
            bool foothold = state.StepSlotPlusOne != 0 && CanReach(rise / 2);
            bool canGrip = !ReturningFromSite && state.RopeSlotPlusOne != 0 && CanReach(ropeHeight - 4);
            if (side == 0 || rise * 16 <= jump + 16 || rise > 12 || !foothold && !canGrip ||
                Math.Abs(feet.Y - floor * 16) > 1f || Math.Abs(goal.Y - top * 16) > 2f ||
                Math.Abs(feet.X - goal.X) > 32 * 16 || CompanionZoneMotion.AtFeet(body, goal)) return false;
            nextConstruction = now + 30;
            // A throttled mount search or a still-pending route is not
            // evidence for spending an item at an open, flyable bank.
            if (DirectBankFlight(body,native,goal)) return false;
            int reads = 0;
            for (int offset = 1; offset <= 5; offset++)
            {
                int bank = (int)(feet.X / 16f) + offset * side;
                if (!CompanionNativeContact.Loaded(bank, floor - 1)) break;
                reads++;
                if (!Main.tile[bank, floor - 1].active()) continue;
                int x = bank - side;
                bool rope = canGrip && state.StepSourceType != ItemID.WoodPlatform &&
                    !CompanionZones.Current.Has(x, floor - ropeHeight, ZoneKind.Interact);
                if (!rope && !foothold) break;
                if ((goal.X - bank * 16 - 8) * side < 0 || !SafeBank(body, x, floor, top, side, ref reads)) break;
                ConstructionCells = reads;
                frame.Activation = CompanionMovementActivation.PlaceStep;
                frame.ItemSlot = (rope ? state.RopeSlotPlusOne : state.StepSlotPlusOne) - 1;
                frame.Sequence = stepSequence = ++sequence;
                stepFloor = floor;
                stepTile = new Point(x, floor - (rope ? ropeHeight : rise / 2));
                stepGoal = goal;
                stepSide = side;
                frame.WorldX = x * 16 + 8;
                frame.WorldY = stepTile.Y * 16 + 8;
                frame.Status = "寻找落脚点";
                return true;
            }
            ConstructionCells = reads;
            return false;
        }

        // No destruction, attachment to houses or modification of wiring.
        // Check the whole approach and both landings, not just the empty aim.
        // A previous step (including a rope) also closes this candidate.
        private bool SafeBank(Player body, int x, int floor, int top, int side, ref int reads)
        {
            var zones = CompanionZones.Current;
            if (!zones.Ready || zones.ForbidBuild || floor - top < 6 || floor - top > 12 ||
                Math.Abs(body.Bottom.Y - floor * 16) > 1f || (x * 16 + 8 - body.Center.X) * side < -4 ||
                Math.Abs(x * 16 + 8 - body.Center.X) > 4 * 16 ||
                zones.Intersects(x - 5, top - 4, x + 5, floor, ZoneKind.Move) ||
                zones.Intersects(x - 1, top, x + 1, floor - 3, ZoneKind.Build)) return false;
            int approach = Math.Max(3, (int)Math.Ceiling(Math.Abs(body.Center.X - (x * 16 + 8)) / 16f));
            for (int i = -5; i <= 5; i++)
                for (int y = top - 4; y <= floor + 1; y++)
                {
                    int column = x + i * side;
                    reads++;
                    if (!CompanionNativeContact.Loaded(column, y)) return false;
                    Tile tile = Main.tile[column, y];
                    // A sealed unsafe dirt backdrop can remain after red
                    // demolition. Never extend this exception to follow,
                    // housing walls, painted or coated backdrops.
                    if (tile.wall != 0 && (!ReturningFromSite ||
                        tile.wall != WallID.DirtUnsafe && (tile.wall < WallID.DirtUnsafe1 || tile.wall > WallID.DirtUnsafe4) ||
                        tile.wallColor() != 0 || tile.invisibleWall() || tile.fullbrightWall()) ||
                        tile.liquid != 0 || tile.wire() || tile.wire2() || tile.wire3() || tile.wire4() ||
                        tile.actuator() || tile.inActive() || tile.color() != 0 || tile.invisibleBlock() ||
                        tile.fullbrightBlock() || tile.halfBrick() || tile.slope() != 0) return false;
                    if (tile.active() && tile.type != TileID.Dirt && tile.type != TileID.Stone && tile.type != TileID.ClayBlock &&
                        tile.type != TileID.Mud && tile.type != TileID.Grass && tile.type != TileID.JungleGrass &&
                        tile.type != TileID.SnowBlock && tile.type != TileID.IceBlock) return false;
                    // Protect only the actual take-off lane, the face carrying
                    // the step and two tiles of landing. Natural hollows in
                    // the bank and changes in height farther away are fine.
                    if (i <= 0 && i >= -approach &&
                        y <= floor && tile.active() != (y == floor)) return false;
                    if (i > 0 && i <= 2 && (y <= top + 1 || i == 1) && y < floor &&
                        tile.active() != (y >= top)) return false;
                }
            return true;
        }

        internal bool StepSiteCurrent(Player body, Point cell, bool rope)
        {
            int reads = 0;
            int floor = stepFloor;
            int side = Math.Sign(lastGoal.X - body.Center.X);
            int top = (int)Math.Round(lastGoal.Y / 16f);
            bool ready = hasGoal && side == stepSide && cell == stepTile && !leavingZone && !TemporaryControl &&
                (!rope || !CompanionZones.Current.Has(cell.X, cell.Y, ZoneKind.Interact)) &&
                SafeBank(body, cell.X, floor, top, side, ref reads);
            ConstructionCells += reads;
            return ready;
        }
    }
}
