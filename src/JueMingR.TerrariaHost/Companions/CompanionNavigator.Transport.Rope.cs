using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {

        // Check the live input at the actual native consumer, after all
        // movement arbitration. A side change always snaps to row*16+22,
        // unlike a first attachment to a continuous rope.
        internal static bool SafePulleyInput(Player body, int side)
        {
            int x = (int)body.Center.X / 16 + side, y = (int)(body.position.Y - 8) / 16;
            if (!ReadRope(x, y, out bool rope)) return false;
            if (!rope) return true;
            if (!Main.tile[x, y].nactive() || !CompanionZones.Current.Ready ||
                CompanionZones.Current.Intersects(x, y, x, y, ZoneKind.Interact)) return false;
            if (side == 0) return PulleySnap(body, x, y) && SafePulleyTravel(body, 0);
            var snap = new Vector2(x * 16 + 8 - body.width / 2, y * 16 + 22);
            if (!CompanionMobilityGeometry.KnownBox(snap - new Vector2(16, 38), snap + body.Size + new Vector2(16))) return false;
            using (CompanionCollisionScope.Save())
            {
                if (Collision.SolidCollision(snap, body.width, body.height)) snap.X -= side * 6;
                if (!CompanionMobilityGeometry.TransportSpace(snap, body.width, body.height) ||
                    CompanionZoneMotion.Enters(body, body.position, snap)) return false;
                // Jump detaches before vertical motion. Otherwise the native
                // update keeps the old velocity but recomputes the rope cell
                // from the new column, just two pixels above the next link.
                // Also cover coasting if the old column vetoes Up or Down.
                if (body.controlJump) return true;
                int input = body.controlUp ? -1 : body.controlDown ? 1 : 0;
                return PulleyTravelFrom(body, snap, 0) && (input == 0 || PulleyTravelFrom(body, snap, input));
            }
        }

        private static bool ReadRope(int x, int y, out bool rope)
        {
            rope = false;
            if (!CompanionMobilityGeometry.Known(x, y)) return false;
            var tile = Main.tile[x, y];
            if (!tile.active()) return true;
            if (Main.tileRope[tile.type]) rope = true;
            else if (tile.type == TileID.MinecartTrack || tile.type == TileID.PlanterBox || TileID.Sets.Platforms[tile.type])
            {
                // A rope can pass through these tiles. IsRope searches
                // for its two neighbouring ends before confirming one.
                if (!CompanionMobilityGeometry.KnownBox(new Vector2(x, y - 5) * 16, new Vector2(x, y + 5) * 16)) return false;
                rope = WorldGen.IsRope(x, y);
            }
            return true;
        }

        internal static bool SafePulleyTravel(Player body, int input) => PulleyTravelFrom(body, body.position, input);

        private static bool PulleyTravelFrom(Player body, Vector2 start, int input)
        {
            int x = (int)(start.X + body.width / 2) / 16, head = (int)(start.Y - 8) / 16;
            if (!ReadRope(x, head - 1, out bool above) || !ReadRope(x, head + 1, out bool below)) return false;
            if (!above && !below) return true; // Down releases an isolated link.

            // On a continuous column Down accelerates instead. Include the
            // full coast after releasing the key (native multiplier 0.7).
            float speed = body.velocity.Y;
            if (input == 0 || speed * input < 0) speed *= .7f;
            if (input != 0)
            {
                speed += input * (speed * input < 3 ? .2f : input < 0 ? .02f : .1f);
                speed = MathHelper.Clamp(speed, -8f, body.maxFallSpeed);
            }
            var end = start + new Vector2(0, speed / .3f);
            int last = (int)(end.Y - 8) / 16;
            if (CompanionZones.Current.Intersects(x, Math.Min(head, last), x, Math.Max(head, last), ZoneKind.Interact) ||
                !CompanionMobilityGeometry.KnownBox(Vector2.Min(start, end) - new Vector2(16),
                    Vector2.Max(start, end) + body.Size + new Vector2(16))) return false;
            if (input != 0)
            {
                // A blocked climb can recenter six pixels to either side.
                // Check the same first open pose that Player.Update uses.
                float step = Math.Abs(body.velocity.Y) + 2;
                var probe = start;
                if (input < 0) probe.Y -= step;
                int height = body.height + (int)step;
                using (CompanionCollisionScope.Save())
                {
                    if (Collision.SolidCollision(probe, body.width, input < 0 ? body.height : height))
                    {
                        probe.X = x * 16 + 8 - body.width / 2 + 6;
                        if (Collision.SolidCollision(probe, body.width, height)) probe.X -= 12;
                        if (!Collision.SolidCollision(probe, body.width, height)) end.X = probe.X;
                    }
                }
            }
            return !CompanionZoneMotion.Enters(body, start, end);
        }

        private static bool PulleySnap(Player body, int column, int row)
        {
            // FindPulley snaps to the nearest of +6, centre and -6, then
            // tries the two sides if the first pose hits a wall. Check the
            // pose the native selector will actually take, not a preferred
            // alternative that could be on the other side of a restriction.
            int center = column * 16 + 8 - body.width / 2;
            if (!CompanionMobilityGeometry.KnownBox(new Vector2(center - 6, row * 16 - 16),
                new Vector2(center + body.width + 6, row * 16 + 32 + body.height))) return false;
            var above = Main.tile[column, row - 1];
            var below = Main.tile[column, row + 1];
            bool single = !(above.active() && Main.tileRope[above.type]) && !(below.active() && Main.tileRope[below.type]);
            float change = body.position.X - center;
            int nearest = change >= 3 ? 6 : change >= -3 ? 0 : -6;
            using (CompanionCollisionScope.Save())
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    int x = center + (attempt == 0 ? nearest : attempt == 1 ? 6 : -6);
                    var snap = new Vector2(x, body.position.Y);
                    if (Collision.SolidCollision(snap, body.width, body.height)) continue;
                    if (single) snap.Y = row * 16 + 22;
                    return CompanionMobilityGeometry.TransportSpace(snap, body.width, body.height) &&
                        !CompanionZoneMotion.Enters(body, body.position, snap);
                }
            return false;
        }

        private bool RopeAt(int x, int y)
        {
            TransportCells++;
            return ReadRope(x, y, out bool rope) && rope && Main.tile[x, y].nactive() &&
                !CompanionZones.Current.Intersects(x, y, x, y, ZoneKind.Interact);
        }

        internal bool ProposeRope(Player body, CompanionMobilityState native, Vector2 goal, ref MotionSuggestion frame)
        {
            var state = native.Observed;
            if (body.mount.Active || body.gravDir != 1 || state.Shimmer || state.Wet && !state.Pulley ||
                native.AwaitingEquipmentObservation || state.GrappleAttached || state.GrappleInFlight ||
                native.Result == CompanionMobilityResult.Started || body.IsRidingTracks ||
                !UseRope(body, goal - body.Bottom, ref frame)) return false;
            frame.ActionId = leg.nextAction;
            return true;
        }

        private bool UseRope(Player body, Vector2 delta, ref MotionSuggestion frame)
        {
            uint now = Main.GameUpdateCount;
            int side = Math.Abs(delta.X) > 8 ? Math.Sign(delta.X) : 0;
            if (ropeDeparture.HasValue)
            {
                if (!body.pulley && !leg.supported && now - ropeDeparture.Value < 42)
                {
                    frame.Jump = body.jump > 0;
                    frame.Move = side;
                    return true;
                }
                ropeDeparture = null;
            }
            int column = (int)body.Center.X / 16, head = (int)(body.position.Y - 8) / 16;
            if (body.pulley)
            {
                if (side == 0 && Math.Abs(delta.Y) <= 18 && RopeAt(column, head)) return true;
                if (delta.Y > 32 && RopeAt(column, head + 1) &&
                    CompanionMobilityGeometry.TransportSpace(body.position + new Vector2(0, 12), body.width, body.height))
                {
                    if (SafePulleyTravel(body, 1)) frame.Vertical = 1;
                    return true;
                }
                bool atTop = !RopeAt(column, head - 1);
                if (!RopeAt(column, head) || delta.Y >= -18 || atTop ||
                    !CompanionMobilityGeometry.TransportSpace(body.position - new Vector2(0, 9), body.width, body.height))
                {
                    // A single link is a legitimate second take-off point.
                    // Pulley jump needs its own pressed frame; FindPulley
                    // required the preceding jump release before attaching.
                    frame.Jump = delta.Y < -4 || side != 0;
                    frame.Move = side;
                    if (!frame.Jump && SafePulleyTravel(body, 1)) frame.Vertical = 1;
                    ropeDeparture = now;
                    ropeStarted = null;
                    return true;
                }
                if (SafePulleyTravel(body, -1)) frame.Vertical = -1;
                return true;
            }
            // The take-off threshold is not a cancellation threshold. The
            // head reaches a single link at an eight-tile lip only after
            // the initial jump has already closed half the height gap.
            if (delta.Y > (ropeStarted.HasValue ? -12 : -72) || body.ropeCount != 0 || body.grappling[0] >= 0 ||
                body.portableStoolInfo.IsInUse || !leg.supported && !ropeStarted.HasValue) return false;

            // Approach from either side, then jump to a nearby high link.
            // Input is chosen from the real head cell each frame, so faster
            // jumps and single links still release at the correct height.
            for (int distance = 0; distance <= 3; distance++)
            {
                int x = column + distance * side;
                for (int up = 0; up <= 5; up++)
                {
                    int y = head - up;
                    if (!RopeAt(x, y)) continue;
                    int lift = up * 16;
                    int offset = (int)Math.Ceiling(Math.Abs(body.Center.X - (x * 16 + 8)));
                    var top = body.position - new Vector2(side < 0 ? Math.Max(0, offset - 6) : 0, lift);
                    if (!CompanionMobilityGeometry.TransportSpace(top, body.width + Math.Max(0, offset - 6), body.height + lift, 16))
                        continue;
                    if (!ropeStarted.HasValue || body.Bottom.Y < ropeBest - 4)
                    {
                        ropeStarted = now;
                        ropeBest = body.Bottom.Y;
                    }
                    if (now - ropeStarted.Value > 35) return false;
                    if (distance != 0)
                    {
                        frame.Move = side;
                        return true;
                    }
                    if (up == 0)
                    {
                        if (!PulleySnap(body, x, y)) return false;
                        frame.Vertical = -1;
                    }
                    else frame.Jump = leg.supported ? body.releaseJump : body.jump > 0;
                    return true;
                }
                if (side == 0) break;
            }
            ropeStarted = null;
            return false;
        }
    }
}
