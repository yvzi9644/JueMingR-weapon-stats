using System;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // A registered tower is a candidate, not proof of NPC, boss or
        // biome admission. The vanilla system owns those decisions.
        private void SurveyPylons(Player body, CompanionMobilityState native, Vector2 goal, ref float best)
        {
            var pylons = Main.PylonSystem.Pylons;
            bool required = facilityMethod == CompanionTravelMethod.RequirePylon;
            float cost = facilityMethod == CompanionTravelMethod.PreferPylon ? 16f : 192f;
            float rise = Math.Abs(body.Bottom.Y - goal.Y);
            bool bypass = !required && rise > 96 && NoProgressFrames >= RetreatAfter && route == null;
            foreach (var destination in pylons)
            {
                var to = new Point(destination.PositionInTiles.X, destination.PositionInTiles.Y);
                if (requiredDestination.HasValue && requiredDestination != to || native.AmbiguousPylonExit(to) ||
                    CompanionMobilityGeometry.Known(to.X, to.Y) && !CompanionMobilityGeometry.PylonPresent(destination)) continue;
                Vector2 top = CompanionMobilityGeometry.PylonTopLeft(body, destination);
                var exit = top + new Vector2(body.width * .5f, body.height);
                if (CompanionZoneMotion.Occupied(body, top)) continue;
                foreach (var source in pylons)
                {
                    ++FacilityPylonPairs;
                    var from = new Point(source.PositionInTiles.X, source.PositionInTiles.Y);
                    if (from == to || requiredSource.HasValue && requiredSource != from ||
                        CompanionMobilityGeometry.Known(from.X, from.Y) && !CompanionMobilityGeometry.PylonPresent(source)) continue;
                    PylonCandidates++;
                    Vector2 entry = source.PositionInTiles.ToWorldCoordinates(24f, 64f);
                    if (CompanionZoneMotion.AtFeet(body, entry)) continue;
                    // Do not bounce between the same two floors while the
                    // terminal has not moved. An explicit order may go back.
                    if (!required && transferredAt.HasValue && Vector2.DistanceSquared(transferGoal, goal) < 160f * 160f &&
                        Vector2.DistanceSquared(transferOrigin, exit) < 96f * 96f) continue;
                    float approachCost = Vector2.Distance(body.Bottom, entry);
                    float after = Vector2.Distance(exit, goal);
                    float score = approachCost + cost + after;
                    // Even a reverse transfer can reach a lower lane that is
                    // sealed off from the current floor. Limit that exception
                    // to a nearby inlet and a substantial level correction.
                    if (bypass && approachCost < 384 && Math.Abs(exit.Y - goal.Y) + 96 < rise &&
                        (after < 640 || after + 96 < Vector2.Distance(body.Bottom, goal)))
                        score = Math.Min(score, (approachCost + after) * .25f);
                    if (score >= best) continue;
                    best = score;
                    approach = new Facility { Action = CompanionMovementActivation.Pylon, Source = from,
                        Destination = to, Entry = entry, Target = destination.PositionInTiles.ToWorldCoordinates(), Exit = exit };
                }
            }
        }

        private bool PylonReady(Player body, CompanionMobilityState native, ref CompanionMobilityFrame frame, out bool inRange)
        {
            inRange = false;
            Point source = approach.Source.Value;
            Vector2 top = approach.Target - new Vector2(0, body.HeightOffsetBoost);
            // The section request must name the actual unknown cell, even
            // when the registered top-left itself has long been loaded.
            awaitingCell = CompanionMobilityGeometry.FirstUnknownTile(top, top + body.Size) ??
                CompanionMobilityGeometry.FirstUnknownTile(new Vector2(source.X * 16, source.Y * 16),
                    new Vector2((source.X + 2) * 16, (source.Y + 3) * 16)) ??
                HostCompanions.MissingPylonBiome(body, source);
            if (awaitingCell.HasValue)
            {
                // Optional links should not freeze a perfectly usable walk.
                // Required travel keeps the section claim and its own expiry.
                if (facilityMethod != CompanionTravelMethod.RequirePylon)
                {
                    refusedAt = Main.GameUpdateCount;
                    ResetFacilities();
                }
                return false;
            }
            if (!CompanionMobilityGeometry.TransportSpace(top, body.width, body.height))
            {
                if (body.mount.Active && native.Observed.CanDismount && supported &&
                    CompanionMobilityGeometry.TransportSpace(approach.Target, (int)body.DefaultSize.X, (int)body.DefaultSize.Y) &&
                    CompanionMobilityGeometry.DismountFits(body))
                {
                    frame.Activation = CompanionMovementActivation.Dismount;
                    frame.ActionId = pendingAction = ++actionId;
                    frame.Sequence = ++sequence;
                }
                else
                {
                    if (facilityMethod == CompanionTravelMethod.RequirePylon) failedTrip = PylonFailure.Unavailable;
                    refusedAt = Main.GameUpdateCount;
                    ResetFacilities();
                }
                return false;
            }
            inRange = CompanionMobilityGeometry.PylonAt(body, approach.Target, out _, source);
            if (!inRange && Vector2.DistanceSquared(body.Bottom, approach.Entry) < 16f * 16f)
            {
                if (facilityMethod == CompanionTravelMethod.RequirePylon) failedTrip = PylonFailure.Unavailable;
                refusedAt = Main.GameUpdateCount;
                ResetFacilities();
                return false;
            }
            return true;
        }
    }
}
