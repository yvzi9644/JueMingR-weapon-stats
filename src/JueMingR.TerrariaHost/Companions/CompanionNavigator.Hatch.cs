using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // This is only a local approach. The mobility receipt remains the
        // sole owner of the eventual close, including a delayed client ACK.
        private Point hatch;
        private int hatchDirection;
        private uint hatchStart;

        private bool CrossHatch(Player body, CompanionMobilityState native, Vector2 goal,
            ref CompanionMobilityFrame frame)
        {
            int side = hatchDirection;
            hatchDirection = 0;
            var state = native.Observed;
            if (!walkDoors || committed || body.mount.Active || state.Pulley || state.GrappleAttached ||
                state.GrappleInFlight || state.DashActive || native.AwaitingEquipmentObservation) return false;
            CompanionDoor door;
            uint now = Main.GameUpdateCount;
            if (side != 0)
            {
                if (now - hatchStart > 120 || !CompanionDoor.TryRead(hatch, out door) ||
                    door.Hinge != hatch || door.Family != CompanionDoorFamily.Trapdoor ||
                    (goal.Y - door.Aperture.Top) * side < -8f ||
                    (side > 0 ? body.Top.Y > door.Aperture.Bottom + 4 : body.Bottom.Y < door.Aperture.Top - 4))
                    return false;
            }
            else
            {
                float dy = goal.Y - body.Bottom.Y;
                if (Math.Abs(dy) < 32f || Math.Abs(goal.X - body.Center.X) > 128f) return false;
                side = Math.Sign(dy);
                if (side > 0 && !supported) return false;
                if (!FindHatch(body, goal, side, CanFly(body, native), out door)) return false;
                hatchStart = now;
                hatch = door.Hinge;
            }
            var aperture = door.Aperture;
            // Once the body has really fallen through, hand steering and
            // rescue back to the airborne controller. While still supported,
            // even an already-open hatch needs a fresh landing check.
            if (side > 0 && !supported) return false;
            float center = aperture.Center.X;
            float dx = center - body.Center.X;
            if (body.width > aperture.Width || Math.Abs(dx) > 48f ||
                native.Action == CompanionMovementActivation.Door && native.Target == door.Target &&
                native.Result == CompanionMobilityResult.Rejected && now - native.Started < RouteCooldown) return false;

            bool lift = side < 0 && CanFly(body, native) && (state.UnlimitedWings || state.WingTime > 0);
            bool near = door.AtApproach(body, side);
            bool aligned = Math.Abs(dx) + Math.Abs(CompanionStepSelector.RestDrift(body.velocity.X,
                state.RunSlowdown * .5f)) <= (aperture.Width - body.width) * .5f;
            if (!door.Open && !door.SwingClear(side) && !door.SwingClear(-side)) return false;
            if (!HatchPath(body, state, aperture, door.Tiles, side, lift))
            {
                if (!supported) { awaitingCell = null; return false; }
                if (!awaitingCell.HasValue) return false;
                GuardBoundary(body, ref frame);
                return true;
            }
            // A borrowed opening has no floor under its center. Prove the
            // last supported approach first, then the descent separately.
            // Requiring ground across the hole would force a blind jump.
            float approach = door.Open && side > 0 ? Math.Sign(dx) *
                Math.Max(0f, Math.Abs(dx) - (aperture.Width - body.width) * .5f - .5f) : dx;
            if (!aligned && (!supported || !DirectApproach(body, approach))) return false;

            passage = 0;
            hatchDirection = side;
            ClearProgram();
            frame.ActionId = pendingAction = ++actionId;
            if (!aligned)
            {
                float brake = CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown);
                if (Math.Abs(dx - brake) > 1f) frame.Move = Math.Sign(dx - brake);
            }
            else
            {
                if (!door.Open && near && native.Result != CompanionMobilityResult.Started)
                {
                    frame.Activation = CompanionMovementActivation.Door;
                    frame.WorldX = door.Target.X;
                    frame.WorldY = door.Target.Y;
                    frame.DoorFamily = door.Family;
                    frame.DoorPass = side;
                    frame.Sequence = ++sequence;
                }
                // Use the same delivered jump/wing key to reach a high
                // hatch and to finish rising after its real opening.
                if (side < 0 && (door.Open || !near || !supported))
                    frame.Jump = supported ? state.ReleaseJump : body.jump > 0 || lift;
            }
            GuardBoundary(body, ref frame);
            return true;
        }

        private bool FindHatch(Player body, Vector2 goal, int side, bool wings, out CompanionDoor door)
        {
            door = default;
            int row = side > 0 ? (int)((body.Bottom.Y + .1f) / 16f) : (int)((body.Top.Y - .1f) / 16f);
            int limit = side > 0 ? 1 : wings ? 12 : 5;
            int column = (int)(body.Center.X / 16f);
            int goalColumn = (int)(goal.X / 16f);
            if (side > 0)
            {
                // A destination on the lower floor can be several tiles
                // beyond the shaft. Inspect only the nearby walking plane.
                int forward = goal.X < body.Center.X ? -1 : 1;
                for (int i = 0; i <= 6; i++)
                {
                    int x = column + forward * ((i + 1) / 2) * (i % 2 == 0 ? -1 : 1);
                    TransportCells++;
                    if (!CompanionMobilityGeometry.Known(x, row)) continue;
                    var tile = Main.tile[x, row];
                    if (tile.nactive() && (tile.type == TileID.TrapdoorClosed || tile.type == TileID.TrapdoorOpen) &&
                        CompanionDoor.TryRead(new Point(x, row), out door)) return true;
                }
                return false;
            }
            for (int probe = 0; probe < (column == goalColumn ? 1 : 2); probe++)
            {
                int x = probe == 0 ? column : goalColumn;
                for (int i = 0; i < limit; i++)
                {
                    int y = row + side * i;
                    if ((goal.Y - y * 16) * side < -8f) break;
                    TransportCells++;
                    if (!CompanionMobilityGeometry.Known(x, y)) break;
                    var tile = Main.tile[x, y];
                    if (!tile.nactive()) continue;
                    if ((tile.type == TileID.TrapdoorClosed || tile.type == TileID.TrapdoorOpen) &&
                        CompanionDoor.TryRead(new Point(x, y), out door)) return true;
                    if (Main.tileSolid[tile.type] && !Main.tileSolidTop[tile.type]) break;
                }
            }
            return false;
        }

        // Probe the real closed fixture as open only in the existing
        // isolated collision copy. A first contact must be survivable and
        // clear the trailing edge. Nothing writes to the actual tile map.
        private bool HatchPath(Player body, CompanionMobilitySnapshot state, Rectangle opening, Rectangle tiles, int side, bool lift)
        {
            var position = new Vector2(opening.Center.X - body.width * .5f, body.position.Y);
            float rise = body.Bottom.Y - opening.Top + 5f;
            if (side < 0 && supported && !lift && CompanionRouteGrid.JumpRise(state) < rise) return false;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            using (new CompanionDoorCollision.Fixture(tiles))
                for (int i = 0; i < CompanionFallSafety.UnboundedDrop; i++)
                {
                    float dy = side > 0 ? 16f : -Math.Min(16f, position.Y + body.height - opening.Top + 5f);
                    if (!CompanionNativeContact.TryMove(body, position, new Vector2(0f, dy), contact,
                        false, out var step, true))
                    {
                        awaitingCell = step.MissingCell;
                        return false;
                    }
                    if (CompanionZoneMotion.Swept(body, position, step.Position) ||
                        CompanionFallSafety.DangerousLiquid(body, step.Position)) return false;
                    if (side < 0 && step.Position.Y + body.height <= opening.Top - 4f) return true;
                    if (side > 0 && step.Ground)
                        return step.Position.Y > opening.Bottom + 4f &&
                            CompanionFallSafety.LandingLoss(body, step.Position, (int)(body.position.Y / 16)) < body.statLife;
                    if ((step.Position.Y - position.Y) * side < .1f) return false;
                    position = step.Position;
                }
            return false;
        }
    }
}
