using JueMingR.Features.Companions;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // Game thread only. Reuse the route grid's knowledge and the team's
    // capture slot. No Player, movement program or mutable tile escapes here.
    internal static class CompanionAscentSurvey
    {
        internal static AscentStep Propose(CompanionAscent ascent, AscentBody body,
            out bool granted, out Point? missing, bool canCapture = true)
        {
            granted = false;
            missing = null;
            // Match the worker's permissions without treating the presence
            // of a marked cell elsewhere in this world as a closed passage.
            // ObserveZones checks the revision before entering this survey.
            var zones = CompanionZones.Current;
            if (!zones.Ready) return default;
            bool restricted = (zones.Kinds & ZoneKind.Move) != 0;
            int x = ascent.MissingX, y = ascent.MissingY;
            if (ascent.Active && ascent.Current == AscentPhase.Pending && x >= 0)
            {
#if DEBUG
                CompanionRoutePlanner.RecordSurvey(1, false);
#endif
                // A missing section is not a failed search. Wait on one cell,
                // without recapturing a whole rectangle every control frame.
                if (CompanionRouteGrid.Classify(x, y) == CompanionRouteGrid.Unknown)
                {
                    missing = new Point(x, y);
                    return ascent.AwaitTurn();
                }
            }
            bool prior = ascent.Active;
            if (!ascent.Begin(body)) return default;
            // A short stride, a resident rider above the same support or a
            // floor without an opening must not consume the worker's slot.
            if (!prior && !HasEntrance(ascent, body))
            {
                ascent.Reset();
                return default;
            }
            if (ascent.Full && (!canCapture || !CompanionRoutePlanner.TryReserveCapture(Main.GameUpdateCount)))
                return ascent.AwaitTurn();
            granted = true;
#if DEBUG
            int reads = 0;
#endif
            for (int column = ascent.Left; column <= ascent.Right; column++)
            {
                uint mask = ascent.Required(column);
                if (mask == 0) continue;
                uint walls = 0, supports = 0, unknown = 0;
                for (int row = ascent.Top; row <= ascent.Bottom; row++)
                {
                    uint bit = 1u << (row - ascent.Top);
                    if ((mask & bit) == 0) continue;
#if DEBUG
                    reads++;
#endif
                    byte cell = CompanionRouteGrid.Classify(column, row);
                    if (cell == CompanionRouteGrid.Unknown)
                    {
                        unknown |= bit;
                        continue;
                    }
                    if (restricted && zones.Intersects(column, row, column, row, ZoneKind.Move))
                    {
                        // A restriction is not a platform. It blocks the body
                        // sweep and can never supply an artificial foothold.
                        walls |= bit;
                        continue;
                    }
                    Tile tile = Main.tile[column, row];
                    // Only dry flat supports can prove this connection.
                    // Slopes, liquids and other media stay with general routing.
                    if (cell == CompanionRouteGrid.Solid || tile.liquid != 0) walls |= bit;
                    if ((cell == CompanionRouteGrid.Solid || cell == CompanionRouteGrid.Platform) &&
                        tile.slope() == 0 && !tile.halfBrick() && tile.liquid == 0) supports |= bit;
                }
                ascent.Column(column, mask, walls, supports, unknown);
            }
#if DEBUG
            CompanionRoutePlanner.RecordSurvey(reads, ascent.Full);
#endif
            AscentStep step = ascent.Decide();
            if (step.Phase == AscentPhase.Pending && ascent.MissingX >= 0)
                missing = new Point(ascent.MissingX, ascent.MissingY);
            return step;
        }

        private static bool HasEntrance(CompanionAscent ascent, AscentBody body)
        {
            int row = (int)(body.GoalY / 16f);
            int target = (int)(body.GoalX / 16f);
            int here = (int)(body.X / 16f);
            byte goal = Surface(target, row);
            if (goal == CompanionRouteGrid.Air) return false;
            if (body.AirStart)
            {
                // A mount may already be hovering over its requested landing.
                // No change of body or transfer away from the stand is needed.
                byte below = Surface(here, row);
                return below == CompanionRouteGrid.Air || below == CompanionRouteGrid.Unknown;
            }
            if (body.Hover || body.CanFly && body.Lift >= body.GroundY - body.GoalY) return true;
            // An unpowered ascent to a continuous shelf needs an opening
            // through its top. A solid roof is still routable by the worker,
            // for example via another opening beyond this window.
            for (int x = ascent.Left; x <= ascent.Right; x++)
            {
                byte cell = Surface(x, row);
                if (cell == CompanionRouteGrid.Unknown) return true;
                if (cell != CompanionRouteGrid.Platform) continue;
                // An opening alone is not an unpowered transfer. A single
                // missing first step already leaves that shaft to the general
                // route (for example a continuous grappling ascent).
                for (int y = ascent.Bottom - 1; y > row && (ascent.Bottom - y) * 16 <= body.JumpRise; --y)
                {
                    byte step = Surface(x, y);
                    if (step == CompanionRouteGrid.Platform || step == CompanionRouteGrid.Unknown) return true;
                    if (step == CompanionRouteGrid.Solid) break;
                }
            }
            return false;
        }

        private static byte Surface(int column, int row)
        {
#if DEBUG
            CompanionRoutePlanner.RecordSurvey(1, false);
#endif
            byte cell = CompanionRouteGrid.Classify(column, row);
            if (cell != CompanionRouteGrid.Solid && cell != CompanionRouteGrid.Platform) return cell;
            Tile tile = Main.tile[column, row];
            return tile.liquid == 0 && tile.slope() == 0 && !tile.halfBrick() ? cell : CompanionRouteGrid.Air;
        }
    }
}
