using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private int wedgeDirection;
        private Vector2 wedgeEntrance, wedgeExit;
        private float wedgeProgress, wedgeEnd;
        private uint wedgeAt;

        // The original collision code owns every impulse. Only an actual
        // inactive mouth followed by matching live teeth can admit steering.
        // Never infer a reversible path or mark another room impassable.
        private bool TryWedge(Player body, Vector2 goal, bool emergency, bool jumpClear, ref CompanionMobilityFrame frame)
        {
            int direction = wedgeDirection;
            wedgeDirection = 0;
            if (leavingZone || committed || body.gravDir != 1 || body.mount.Active || body.wet || body.pulley ||
                body.width != Player.defaultWidth || body.height != Player.defaultHeight || body.grappling[0] >= 0) return false;
            var feet = body.Bottom;
            uint now = Main.GameUpdateCount;
            if (direction == 0)
            {
                if (!supported || emergency || route != null || routeMissing.HasValue || missingContact.HasValue ||
                    goal.Y - feet.Y < 32f || Math.Abs(body.velocity.X) > 1f) return false;
                int roof = (int)(body.Top.Y / 16f);
                for (int side = 1; side >= -1; side -= 2)
                {
                    int mouth = (int)((feet.X + side * body.width * .5f) / 16f);
                    AgilityCells++;
                    if (!CompanionMobilityGeometry.Known(mouth, roof)) continue;
                    var tile = Main.tile[mouth, roof];
                    if (!tile.active() || !tile.inActive() || tile.slope() != (side > 0 ? 4 : 3)) continue;
                    // Admit a short, fully surveyed strip only. The far
                    // shoulder must clear the final tooth onto real support.
                    for (int pairs = 1; pairs <= 2; pairs++)
                    {
                        float edge = (mouth + (side < 0 ? 1 : 0) + pairs * 2 * side) * 16f;
                        var exit = new Vector2(edge + side * (body.width * .5f + .5f), feet.Y);
                        if (!CompanionMobilityGeometry.ClearBody(CompanionNativeContact.TopLeft(body, exit), body.width, body.height)) continue;
                        if (!CompanionHoikContact.Matches(body, feet, exit) || !WedgeOutlet(body, exit, goal, side, out float end)) continue;
                        wedgeEntrance = feet;
                        wedgeExit = exit;
                        wedgeEnd = end;
                        wedgeProgress = feet.X;
                        wedgeAt = now;
                        direction = side;
                        break;
                    }
                    if (direction != 0) break;
                }
                if (direction == 0) return false;
            }
            bool inside = direction * (feet.X - wedgeEntrance.X) > body.width && direction * (wedgeExit.X - feet.X) > 0;
            if (Math.Abs(feet.Y - wedgeEntrance.Y) > .125f || (wedgeEnd - feet.X) * direction <= 0 ||
                emergency && (!inside || jumpClear) ||
                !CompanionHoikContact.Matches(body, wedgeEntrance, wedgeExit) ||
                CompanionZoneMotion.Swept(body, body.position, new Vector2(wedgeEnd - body.width * .5f, body.position.Y))) return false;
            if ((feet.X - wedgeProgress) * direction > .5f)
            {
                wedgeProgress = feet.X;
                wedgeAt = now;
            }
            else if (now - wedgeAt > 40) return false;
            if ((wedgeExit.X - feet.X) * direction < 4f &&
                !WedgeOutlet(body, wedgeExit, goal, direction, out wedgeEnd)) return false;
            wedgeDirection = direction;
            StopFlight();
            ClearProgram();
            frame.Move = direction;
            frame.ActionId = pendingAction = ++actionId;
            GuardBoundary(body, ref frame);
            return true;
        }

        private bool WedgeOutlet(Player body, Vector2 exit, Vector2 goal, int side, out float end)
        {
            end = exit.X;
            var position = CompanionNativeContact.TopLeft(body, exit);
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            // Moving away from the target is useful only if the same lane
            // opens into a nearby, safe descent toward its actual level.
            for (int i = 0; i < 5; i++)
            {
                var next = position + new Vector2(side * 16, 0);
                if (!CompanionMobilityGeometry.ClearBody(next, body.width, body.height) ||
                    CompanionZoneMotion.Swept(body, position, next) ||
                    !CompanionNativeContact.TryMove(body, next, new Vector2(0, 2), contact, false, out var floor)) return false;
                position = next;
                if (floor.Ground) continue;
                end = position.X + body.width * .5f;
                for (int row = 0; row < 16; row++)
                {
                    if (!CompanionNativeContact.TryMove(body, position, new Vector2(0f, 16f), contact, false, out var step) ||
                        CompanionZoneMotion.Swept(body, position, step.Position) ||
                        CompanionFallSafety.DangerousLiquid(body, step.Position)) return false;
                    position = step.Position;
                    if (step.Ground) return Math.Abs(position.Y + body.height - goal.Y) <= 32f &&
                        CompanionFallSafety.LandingLoss(body, position, (int)(body.position.Y / 16f)) < body.statLife;
                }
                return false;
            }
            return false;
        }
    }
}
