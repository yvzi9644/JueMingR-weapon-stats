using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // A point destination keeps its authorized pose even when the current
    // body needs a slightly different native contact to stand there.
    internal readonly struct NavigationStandAnchor
    {
        internal readonly Vector2 Feet;
        internal readonly float Gravity;
        internal readonly bool? Grounded;
        private readonly bool observedPose, mapMarker, sameColumn;

        internal NavigationStandAnchor(Vector2 feet, float gravity, bool? grounded, bool observedPose = false, bool mapMarker = false, bool sameColumn = false)
        { Feet = feet; Gravity = gravity; Grounded = grounded; this.observedPose = observedPose; this.mapMarker = mapMarker; this.sameColumn = sameColumn || mapMarker; }

        internal int WidthSamples(Player body) => Math.Max(0, (int)Math.Min(body.width * .5f - .1f, 12f)) * 2 + 1;

        internal bool TryFooting(Player body, float x, out Vector2 feet, out Point? missing, Vector2? projectedShape = null)
        {
            feet = default;
            missing = null;
            var shape = projectedShape ?? body.Size;
            int width = (int)shape.X, height = (int)shape.Y;
            // Every alternative body still occupies the original point's
            // column. A nearby wall cannot substitute a pose on its far side.
            if (Math.Abs(x - Feet.X) >= width * .5f || Grounded == true && body.gravDir != Gravity) return false;
            const float border = 640f; // Player.BordersMovement
            float gravity = body.gravDir < 0 ? -1f : 1f;
            // A captured native pose with missing contacts has not proved an
            // airborne receiving region. After the section loads, retain the
            // original contact plane unless the sender was observed airborne.
            bool onContactPlane = Grounded == true || observedPose && !Grounded.HasValue;
            var offset = new Vector2(width * .5f, gravity > 0 ? height : 0);
            var position = new Vector2(x, Feet.Y) - offset;
            if (position.X < Main.leftWorld + border || position.X + width > Main.rightWorld - border ||
                position.Y < Main.topWorld + border || position.Y + height > Main.bottomWorld - border) return false;
            var platforms = CompanionNativeContact.PlatformContact.Geometry(gravity > 0);
            if (!CompanionNativeContact.TryMoveShape(body, width, height, position, Vector2.Zero, platforms, false, out var initial))
            {
                missing = initial.MissingCell;
                return mapMarker && !missing.HasValue &&
                    TryMarkerSurface(body, position, offset, width, height, gravity, platforms, out feet, out missing);
            }
            // A slope can correct the initial contact by a fraction. The
            // original column and the first one-way receiving plane still own it.
            if (Math.Abs(initial.Position.X - position.X) > .05f ||
                Math.Abs(initial.Position.Y - position.Y) > Math.Abs(x - Feet.X) + 2f) return false;
            position = initial.Position;
            float remaining = onContactPlane ? Math.Abs(x - Feet.X) + 2f : 160f;
            while (remaining > 0f)
            {
                float stride = Math.Min(remaining, 8f);
                if (!CompanionNativeContact.TryMoveShape(body, width, height, position, new Vector2(0f, gravity * stride), platforms, false, out var next))
                {
                    missing = next.MissingCell;
                    return false;
                }
                if (Math.Abs(next.Position.X - position.X) > .05f ||
                    CompanionMobilityGeometry.TouchesLava(next.Position, width, height) ||
                    CompanionMobilityGeometry.TouchesShimmer(next.Position, width, height)) return false;
                position = next.Position;
                if (next.Ground)
                {
                    feet = position + offset;
                    return !onContactPlane || Math.Abs(feet.Y - Feet.Y) <= Math.Abs(x - Feet.X) + 2f;
                }
                remaining -= stride;
            }
            return false;
        }

        private bool TryMarkerSurface(Player body, Vector2 position, Vector2 offset, int width, int height, float gravity,
            CompanionNativeContact.PlatformContact platforms, out Vector2 feet, out Point? missing)
        {
            feet = default;
            missing = null;
            // Continuous map coordinates can be inside the visible block.
            // Search only toward the receiving edge of that clicked tile.
            // Native contact with the complete body supplies the surface;
            // the block's full row, half brick and slopes need no fixed fudge.
            var cell = Feet.ToTileCoordinates();
            if (!CompanionNativeContact.Loaded(cell.X, cell.Y) ||
                !Collision.IsWorldPointSolid(Feet, treatPlatformsAsNonSolid: true)) return false;
            float edge = (cell.Y + (gravity < 0 ? 1 : 0)) * 16f;
            float y = gravity > 0 ? (float)Math.Floor(Feet.Y) : (float)Math.Ceiling(Feet.Y);
            if (Math.Abs(y - Feet.Y) < .001f) y -= gravity;
            for (; (y - edge) * gravity >= 0f; y -= gravity)
            {
                var seed = new Vector2(position.X, y - offset.Y);
                if (!CompanionNativeContact.TryMoveShape(body, width, height, seed, Vector2.Zero, platforms, false, out var open))
                {
                    if (!open.MissingCell.HasValue) continue;
                    missing = open.MissingCell;
                    return false;
                }
                if (Math.Abs(open.Position.X - seed.X) > .05f) return false;
                float distance = (Feet.Y - (open.Position.Y + offset.Y)) * gravity;
                if (distance <= 0f) continue;
                if (!CompanionNativeContact.TryMoveShape(body, width, height, open.Position, new Vector2(0, gravity * (distance + .05f)),
                    platforms, false, out var surface))
                {
                    missing = surface.MissingCell;
                    return false;
                }
                var landing = surface.Position + offset;
                if (!surface.Ground || Math.Abs(surface.Position.X - seed.X) > .05f ||
                    (landing.Y - edge) * gravity < -.05f || (landing.Y - Feet.Y) * gravity > .05f ||
                    CompanionMobilityGeometry.TouchesLava(surface.Position, width, height) ||
                    CompanionMobilityGeometry.TouchesShimmer(surface.Position, width, height)) return false;
                feet = landing;
                return true;
            }
            return false;
        }

        // Keep the original map column inside the actual body even if the
        // route approaches an allowed neighboring position at its margin.
        internal float TravelSpacing(Player body, Vector2 selected) => sameColumn
            ? Math.Max(.5f, body.width * .5f - Math.Abs(selected.X - Feet.X) - .5f)
            : body.width;

        internal bool Receives(Player body, Vector2 selected, out Point? missing)
        {
            if (!TryFooting(body, selected.X, out var current, out missing) ||
                Vector2.DistanceSquared(current, selected) > .25f) return false;
            if (sameColumn)
            {
                var actual = CompanionNativeContact.Feet(body);
                if (Math.Abs(actual.X - Feet.X) >= body.width * .5f) return false;
                // A legal slope can put the current foot at a different
                // height from the selected X. Read that actual same-column
                // surface and still require the native connection below.
                if (Math.Abs(actual.Y - current.Y) > .5f &&
                    (!TryFooting(body, actual.X, out var actualSurface, out missing) ||
                        Math.Abs(actual.Y - actualSurface.Y) > .5f)) return false;
            }
            return CompanionNativeContact.ObservedSupport(body) && CompanionGroundRun.ConnectGroundTarget(body, current);
        }
    }
}
