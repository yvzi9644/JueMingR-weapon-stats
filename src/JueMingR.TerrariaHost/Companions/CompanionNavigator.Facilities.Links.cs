using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        private struct PortalOption
        {
            internal float Cost;
            internal int Owner, Side;
        }
        private PortalOption[] portalOptions;

        private void SurveyOtherFacilities(Player body, CompanionMobilityState native, Vector2 goal,
            float distance, ref float best)
        {
            if (distance > 192f && !body.mount.Active && CompanionMobilityGeometry.HasActivePortal)
            {
                // A deep shaft can consume the entire landing horizon.
                // Rank cheaply before simulating a bounded shortlist, even
                // in a world with a pair registered for every player slot.
                if (portalOptions == null) portalOptions = new PortalOption[4];
                int count = 0;
                int[,] portals = CompanionMobilityGeometry.PortalIndex;
                for (int owner = 0; owner < portals.GetLength(0); owner++)
                {
                    FacilityPortalSlots += 2;
                    if (portals[owner, 0] < 0 || portals[owner, 1] < 0) continue;
                    for (int side = 0; side < 2; side++)
                    {
                        if (!CompanionMobilityGeometry.PortalPair(portals, owner, side, out var from, out var to)) continue;
                        var entry = from.Center + new Vector2(0, body.height * .5f);
                        var top = CompanionMobilityGeometry.PortalExit(body, to);
                        var exit = top + new Vector2(body.width * .5f, body.height);
                        float cost = Vector2.Distance(body.Bottom, entry) + 192f + Vector2.Distance(exit, goal);
                        if (cost >= best || count == portalOptions.Length && cost >= portalOptions[count - 1].Cost) continue;
                        int index = Math.Min(count, portalOptions.Length - 1);
                        while (index > 0 && cost < portalOptions[index - 1].Cost)
                        {
                            portalOptions[index] = portalOptions[index - 1];
                            index--;
                        }
                        portalOptions[index] = new PortalOption { Owner = owner, Side = side, Cost = cost };
                        if (count < portalOptions.Length) count++;
                    }
                }
                for (int i = 0; i < count; ++i)
                {
                    var option = portalOptions[i];
                    if (!CompanionMobilityGeometry.PortalPair(portals, option.Owner, option.Side, out var from, out var to)) continue;
                    var top = CompanionMobilityGeometry.PortalExit(body, to);
                    FacilityPortalLandings++;
                    if (!CompanionMobilityGeometry.PortalAllowed(body, from, to, top, 32)) continue;
                    approach = new Facility { Action = CompanionMovementActivation.Portal,
                        Entry = from.Center + new Vector2(0, body.height * .5f), Target = from.Center,
                        Exit = top + new Vector2(body.width * .5f, body.height), Portal = new CompanionPortalPair(from, to) };
                    best = option.Cost;
                    break;
                }
            }

            // Inspect only nearby switches, at most two actual circuits per
            // survey. Their topology and occupants are rechecked at dispatch.
            if (distance > 192f && best > 192f)
            {
                Point center = body.Center.ToTileCoordinates();
                int remaining = 2;
                for (int y = center.Y - 5; y <= center.Y + 5 && remaining > 0; ++y)
                    for (int x = center.X - 7; x <= center.X + 7 && remaining > 0; ++x)
                    {
                        ++FacilitySwitchCells;
                        if (!CompanionMobilityGeometry.Known(x, y) || Main.tile[x, y].type != TileID.Switches ||
                            !Main.tile[x, y].nactive() || CompanionZones.Current.Has(x, y, ZoneKind.Interact)) continue;
                        remaining--;
                        ++FacilityCircuits;
                        Point trigger = new Point(x, y);
                        if (!CompanionTeleporter.TryPads(trigger, out var first, out var second)) continue;
                        ConsiderCircuit(body, native, goal, trigger, first, second, ref best);
                        ConsiderCircuit(body, native, goal, trigger, second, first, ref best);
                    }
            }

            var state = native.Observed;
            if (state.CanUseRod && state.RodSlot >= 0 && !state.HandBusy && distance >= 160f && distance <= 500f &&
                best > 96 && CompanionNativeContact.Supported(body, CompanionNativeContact.TopLeft(body, goal)) &&
                CompanionMobilityGeometry.RodAim(body, goal, false, out _))
                approach = new Facility { Action = CompanionMovementActivation.Rod, Target = goal, Slot = state.RodSlot };
        }

        private void ConsiderCircuit(Player body, CompanionMobilityState native, Vector2 goal, Point trigger, Point from, Point to, ref float best)
        {
            var entry = new Vector2(from.X * 16 + 24, from.Y * 16);
            var exit = new Vector2(to.X * 16 + 24, to.Y * 16);
            float cost = Vector2.Distance(body.Bottom, entry) + 192f + Vector2.Distance(exit, goal);
            if (cost >= best || native.AmbiguousPadExit(CompanionNativeContact.TopLeft(body, exit)) ||
                CompanionZones.Current.Intersects(from.X, from.Y, from.X + 2, from.Y, ZoneKind.Interact) ||
                CompanionZones.Current.Intersects(to.X, to.Y, to.X + 2, to.Y, ZoneKind.Interact) ||
                !CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body, entry), body.width, body.height) ||
                !CompanionMobilityGeometry.TransportSpace(CompanionNativeContact.TopLeft(body, exit), body.width, body.height)) return;
            approach = new Facility { Action = CompanionMovementActivation.Teleporter, Entry = entry,
                Target = new Vector2(trigger.X * 16 + 8, trigger.Y * 16 + 8), Exit = exit };
            best = cost;
        }

        private bool ExecuteOtherFacility(Player body, CompanionMobilityState native, Facility link, ref CompanionMobilityFrame frame)
        {
            if (link.Action == CompanionMovementActivation.Rod) return SubmitFacility(link, native, ref frame);
            if (link.Action == CompanionMovementActivation.Portal &&
                CompanionMobilityGeometry.PortalEntry(body, link.Target, link.Portal, out _, out _, out _))
                return SubmitFacility(link, native, ref frame);
            if (link.Action == CompanionMovementActivation.Teleporter &&
                Math.Abs(body.Bottom.X - link.Entry.X) <= 16f && Math.Abs(body.Bottom.Y - link.Entry.Y) <= 4f)
            {
                if (CompanionTeleporter.TryDestination(body, link.Target.ToTileCoordinates(), out var destination) &&
                    Vector2.DistanceSquared(destination - body.position, link.Exit - link.Entry) <= 1f)
                    return SubmitFacility(link, native, ref frame);
                refusedAt = Main.GameUpdateCount;
                ResetFacilities();
                return true;
            }
            return false;
        }
    }
}
