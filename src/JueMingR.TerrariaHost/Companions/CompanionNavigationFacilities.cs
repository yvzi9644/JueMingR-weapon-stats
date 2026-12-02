using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal static class CompanionNavigationFacilities
    {
        internal static bool HasNearbyTrack(Vector2 feet, NavigationBudget budget)
        {
            var tile = feet.ToTileCoordinates();
            for (int y = tile.Y - 4; y <= tile.Y; y++)
                for (int x = tile.X - 1; x <= tile.X + 1; x++)
                {
                    if (!budget.TryTiles()) return false;
                    if (CompanionNativeContact.Loaded(x, y) && Main.tile[x, y].nactive() &&
                        Main.tile[x, y].type == TileID.MinecartTrack) return true;
                }
            return false;
        }

        internal static void Collect(Player body, CompanionMobilitySnapshot state, Vector2 target,
            NavigationWorld world, NavigationBudget budget, List<NavigationTransition> links, CompanionTravelMethod method,
            Point? source, Point? destination)
        {
            if (state.Controlled || method == CompanionTravelMethod.Walk) return;
            if (method != CompanionTravelMethod.ForbidPylon)
                CompanionMobilityGeometry.ReadPylonLinks(body, budget, links, source, destination);
            if (method == CompanionTravelMethod.RequirePylon) return;
            CompanionMobilityGeometry.ReadPortalLinks(body, budget, links);
            CompanionMobilityWiring.ReadLinks(body, target, world, budget, links);
        }

        internal static bool ImprovesDirect(Vector2 feet, Vector2 target, float directDistance, float stopBand,
            IReadOnlyList<NavigationTransition> links, bool preferPylon)
        {
            foreach (var edge in links)
            {
                float cost = (preferPylon && edge.Detail == NavigationTraversalDetail.Pylon ?
                    NavigationTransition.PreferredPylonCost : NavigationTransition.FacilityCost) * 16f;
                if (Vector2.Distance(feet, edge.From) + cost + Vector2.Distance(edge.To, target) + stopBand < directDistance)
                    return true;
            }
            return false;
        }

        internal static bool CanCompareRod(Player body, CompanionMobilitySnapshot state, float distance) =>
            body.gravDir >= 0 && state.CanUseRod && state.RodSlot >= 0 && distance >= 160f && distance <= 500f;

        internal static NavigationTransition? ReadLocalRod(Player body, Vector2 feet, Vector2 target)
        {
            // A Rod link belongs to this body's live approach and receiving
            // point. Moving either endpoint never rebuilds the static index.
            var pose = CompanionNativeContact.TopLeft(body, target);
            if (!CompanionNativeContact.Supported(body, pose) || !CompanionMobilityGeometry.RodAim(body, target, false, out _))
                return null;
            return new NavigationTransition(NavigationAction.Facility, feet, target,
                irreversible: true, detail: NavigationTraversalDetail.Rod);
        }

    }

    // A node only needs facility inlets that its ordinary local edges can
    // approach. Graph slices continue through every such inlet without a
    // world-wide top-N or term based on the direction of the final goal.
    internal sealed class NavigationFacilityIndex
    {
        private const int Band = 128;
        private readonly Dictionary<Point, List<NavigationTransition>> byInlet =
            new Dictionary<Point, List<NavigationTransition>>();

        internal NavigationFacilityIndex(IReadOnlyList<NavigationTransition> facilities)
        {
            foreach (var link in facilities)
            {
                Point band = BandAt(link.From);
                if (!byInlet.TryGetValue(band, out var links)) byInlet.Add(band, links = new List<NavigationTransition>());
                links.Add(link);
            }
        }

        internal void ReadNearby(Vector2 point, List<NavigationTransition> nearby)
        {
            nearby.Clear();
            if (byInlet.Count == 0) return;
            // The graph cell can differ from the physical rail/foot anchor
            // carried by a traversal. TryFacility still checks actual range.
            var margin = new Vector2(160f);
            Point first = BandAt(point - margin), last = BandAt(point + margin);
            for (int y = first.Y; y <= last.Y; y++)
                for (int x = first.X; x <= last.X; x++)
                    if (byInlet.TryGetValue(new Point(x, y), out var links)) nearby.AddRange(links);
        }

        internal float DistanceToAnyInletBand(Vector2 point)
        {
            float best = float.PositiveInfinity;
            foreach (Point band in byInlet.Keys)
            {
                var corner = new Vector2(band.X * Band, band.Y * Band);
                float distance = Vector2.Distance(point, Vector2.Clamp(point, corner, corner + new Vector2(Band)));
                best = Math.Min(best, distance);
            }
            return best;
        }

        private static Point BandAt(Vector2 point) =>
            new Point((int)Math.Floor(point.X / Band), (int)Math.Floor(point.Y / Band));
    }
}
