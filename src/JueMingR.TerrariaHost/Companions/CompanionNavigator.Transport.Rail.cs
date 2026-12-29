using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private float? railExitX;
        private int sampledRail, retreatRail;

        private void ForgetRailExit()
        {
            railExitX = null;
            sampledRail = -1;
            retreatRail = 0;
        }

        private bool OnRail(int x, int y)
        {
            TransportCells++;
            return CompanionMobilityGeometry.Rail(x, y);
        }

        private bool BoardRail(Player body, Vector2 delta, ref CompanionMobilityFrame frame)
        {
            if (!supported || Math.Abs(delta.X) < 176 || Math.Abs(delta.Y) > 64 ||
                CompanionMobilityGeometry.CartType(body) < 0) return false;
            int side = Math.Sign(delta.X), column = (int)body.Center.X / 16;
            int baseline = (int)body.Bottom.Y / 16 - 2;
            // Do not hook a lone track decoration. Require a connected run
            // toward the owner and a clear pull before committing the hand.
            for (int ahead = 0; ahead <= 3; ahead++)
                for (int y = baseline - 1; y <= baseline + 1; y++)
                {
                    int x = column + ahead * side;
                    if (!OnRail(x, y) || !OnRail(x + side, y) || !OnRail(x + side * 2, y)) continue;
                    var target = new Vector2(x * 16 + 8, y * 16 + 8);
                    if (!CompanionMobilityGeometry.TrackEntry(body, target)) continue;
                    frame.Activation = CompanionMovementActivation.QuickCart;
                    frame.WorldX = target.X;
                    frame.WorldY = target.Y;
                    return true;
                }
            return false;
        }

        private bool RideRail(Player body, CompanionMobilitySnapshot state, Vector2 delta, ref CompanionMobilityFrame frame)
        {
            int side = Math.Sign(delta.X);
            int direction = Math.Abs(body.velocity.X) > .1f ? Math.Sign(body.velocity.X) : side;
            float speed = Math.Abs(body.velocity.X);
            int x = (int)body.Center.X / 16, y = (int)(body.Center.Y + body.MinecartSettings.MagnetOffset.Y) / 16;
            // Remember only an exit the actual rider passed, once per
            // column. It is a steering hint, never proof of a safe landing.
            if (body.onTrack && sampledRail != x && retreatRail == 0)
            {
                sampledRail = x;
                if (state.CanDismount && SafeRailExit(body)) railExitX = body.Center.X;
            }
            if (retreatRail != 0)
            {
                if (side == retreatRail && Math.Abs(delta.X) >= 72 && Math.Abs(delta.Y) <= 96)
                    retreatRail = 0; // The owner is now ahead on this rail.
                else return BackToRailExit(body, state, x, y, ref frame);
            }
            int check = 2 + (int)Math.Min(7, speed * speed / (32 * Math.Max(.1f, body.runSlowdown)));
            bool end = !body.onTrack || direction == 0;
            for (int step = 1; !end && step <= check; step++)
            {
                x += direction;
                if (!OnRail(x, y))
                {
                    if (OnRail(x, y - 1)) y--;
                    else if (OnRail(x, y + 1)) y++;
                    else end = true;
                }
            }
            if (end || side != direction || Math.Abs(delta.X) < 72 || Math.Abs(delta.Y) > 96)
            {
                if (speed > .4f) frame.Move = -direction;
                else if (state.CanDismount && SafeRailExit(body))
                    frame.Activation = CompanionMovementActivation.Dismount;
                else if (body.onTrack && railExitX.HasValue && Math.Abs(railExitX.Value - body.Center.X) <= 12 * 16)
                {
                    retreatRail = Math.Sign(railExitX.Value - body.Center.X);
                    if (retreatRail != 0) return BackToRailExit(body, state, (int)body.Center.X / 16,
                        (int)(body.Center.Y + body.MinecartSettings.MagnetOffset.Y) / 16, ref frame);
                }
                return true;
            }
            frame.Move = side;
            frame.Vertical = Math.Abs(delta.Y) > 32 ? Math.Sign(delta.Y) : 0;
            return true;
        }

        private bool BackToRailExit(Player body, CompanionMobilitySnapshot state, int x, int y, ref CompanionMobilityFrame frame)
        {
            float speed = body.velocity.X * retreatRail;
            // Once the owner has been passed, normal steering would brake
            // every frame. Keep a slow reverse command only on a contiguous
            // known rail. Revalidate the real body and floor before exit.
            bool exit = state.CanDismount && SafeRailExit(body);
            bool stop = exit || !body.onTrack || !railExitX.HasValue ||
                (railExitX.Value - body.Center.X) * retreatRail <= 0 || !OnRail(x, y) ||
                !OnRail(x + retreatRail, y) || !Corridor(body, body.width, body.height, retreatRail, 16);
            if (stop)
            {
                if (Math.Abs(speed) > .4f) frame.Move = -Math.Sign(body.velocity.X);
                else if (exit) frame.Activation = CompanionMovementActivation.Dismount;
            }
            else if (speed < 1.5f) frame.Move = retreatRail;
            return true;
        }

        private static bool SafeRailExit(Player body)
        {
            using (CompanionCollisionScope.Save())
            {
                if (!Collision.TryChangingSizeFromBottomCenter(body.Hitbox, 20, 42, out var ordinary)) return false;
                var position = new Vector2(ordinary.X, ordinary.Y);
                // TileCollision searches the neighbourhood of the starting
                // box. A single 64-pixel call skips a floor two tiles below.
                for (int depth = 0; depth < 64; depth += 8)
                {
                    var pose = position + new Vector2(0, depth);
                    if (!CompanionMobilityGeometry.KnownBox(pose - new Vector2(16), pose + new Vector2(36, 66))) return false;
                    var fall = Collision.TileCollision(pose, new Vector2(0, 8), 20, 42);
                    if (!CompanionMobilityGeometry.TransportSpace(pose, 20, 42 + (int)fall.Y)) return false;
                    if (fall.Y < 8) return true;
                }
                return false;
            }
        }
    }
}
