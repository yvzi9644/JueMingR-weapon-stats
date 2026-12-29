using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private uint nextConstruction;
        private int stepSequence, stepSide, stepFloor;
        private Point stepTile;
        private Vector2 stepGoal;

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

        // Never spend materials on a pending/partial route, a chase in the
        // air or a tactical goal. A failed search plus an actual local
        // cliff is required. A region limit alone proves no such thing.
        private bool TryConstruction(Player body, CompanionMobilityState native, Vector2 goal, ref CompanionMobilityFrame frame)
        {
            ConstructionCells = 0;
            var state = native.Observed;
            uint now = Main.GameUpdateCount;
            if (CompanionZones.Current.ForbidBuild || state.StepSlotPlusOne == 0 && state.RopeSlotPlusOne == 0 ||
                committed || !supported || Flying || leavingZone || TemporaryControl ||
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
            bool canGrip = state.RopeSlotPlusOne != 0 && CanReach(ropeHeight - 4);
            if (side == 0 || rise * 16 <= jump + 16 || rise > 12 || !foothold && !canGrip ||
                Math.Abs(feet.Y - floor * 16) > 1f || Math.Abs(goal.Y - top * 16) > 2f ||
                Math.Abs(feet.X - goal.X) > 32 * 16 || CompanionZoneMotion.AtFeet(body, goal)) return false;
            nextConstruction = now + 30;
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
                ClearProgram();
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
        private static bool SafeBank(Player body, int x, int floor, int top, int side, ref int reads)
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
                    if (tile.wall != 0 || tile.liquid != 0 || tile.wire() || tile.wire2() || tile.wire3() || tile.wire4() ||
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
