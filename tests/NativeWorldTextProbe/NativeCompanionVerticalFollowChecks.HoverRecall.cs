using System;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void HoverRecallRegression(object context, object host, object profiles, Player human)
        {
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var before = current.GetValue(null);
            try
            {
                PublishZone(host, 0, 0, 0, 0, "None");
                HoverRecall(context, host, profiles, human, false);
                HoverRecall(context, host, profiles, human, false, 10);
                HoverRecall(context, host, profiles, human, false, 12);
                HoverRecall(context, host, profiles, human, false, -10);
                HoverRecall(context, host, profiles, human, true);
            }
            finally
            {
                if (human.mount.Active) human.mount.Dismount(human);
                current.SetValue(null, before);
            }
        }

        private static void HoverRecall(object context, object host, object profiles, Player human, bool wall, int rise = 0,
            bool overlapPlatform = false)
        {
            var goal = new Vector2(RoomX(75) + (wall ? 4 : 0), overlapPlatform ? 76 * 16 + 8 : 70 * 16);
            var start = goal - new Vector2(wall ? 48 : 18, rise);
            string name = overlapPlatform ? "hover-overlap" : wall ? "fly-wall" : "fly-near" + rise;
            using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, goal, () =>
            {
                PlaceFixtureStrip(43, 129, 97, TileID.Stone);
                // Both brooms ignore this platform in native motion. Their
                // occupied boxes straddle it throughout the blocked timeout.
                if (overlapPlatform) PlaceFixtureStrip(43, 129, 76, TileID.Platforms);
                if (wall)
                {
                    for (int y = 66; y < 97; ++y) PlaceFixtureStrip(74, 74, y, TileID.Stone);
                    PlaceFixtureStrip(43, 129, 66, TileID.Stone);
                    PlaceFixtureStrip(43, 129, 71, TileID.Stone);
                }
            }))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.WitchBroom);
                body.mount.SetMount(MountID.WitchBroom, body);
                body.Bottom = start;
                human.mount.SetMount(MountID.WitchBroom, human);
                human.Bottom = goal;
                var settings = NativeCompanionAutoTeleportChecks.Preferences();
                settings.AutoTeleportBlockedSeconds = 5;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                Require((bool)Call(host, "SetBehavior", profile.Id, settings), "enable blocked-only automatic recall");
                for (int i = 0; i < 400 && run.NativeRelocations == 0; ++i)
                {
                    run.Step();
                    if (!wall)
                        Require(body.mount.Active && body.Bottom.Y >= Math.Min(start.Y, goal.Y) - 8f &&
                            body.Bottom.Y <= Math.Max(start.Y, goal.Y) + 8f,
                            $"close hover must not dive or dismount before settling: rise={rise} tick={i} feet={body.Bottom}");
                }
                if (wall)
                {
                    Require(run.NativeRelocations == 1 && (bool)Get(run.Actor, "LastRecallWasAutomatic"),
                        $"an actual wall must still trigger blocked recall: feet={body.Bottom} owner={human.Bottom} teleports={run.NativeRelocations}");
                }
                else
                {
                    var clock = Get(run.Actor, "AutoTeleport");
                    bool settled = rise == 0 || rise == 10 ? body.Bottom == start :
                        body.Bottom != start && Math.Abs(goal.Y - body.Bottom.Y) <= 8f;
                    Require(run.NativeRelocations == 0 && settled && human.Bottom == goal &&
                        body.mount.Active && (long)Get(clock, "blockedUpdates") == 0 && !(bool)Get(clock, "HasCandidate"),
                        $"hover at dx=18 rise={rise} must settle without blocked recall, feet={body.Bottom}");
                    Console.WriteLine($"NAV hover dx=18 rise={rise} finalRise={goal.Y - body.Bottom.Y} blocked={Get(clock, "blockedUpdates")} teleports={run.NativeRelocations}");
                    // Reuse the settled owner sample before the next native
                    // update. Ride still approaches at +12 and -10.
                    if (rise == 10)
                    {
                        var nav = Navigator(run.Actor);
                        Require((bool)Call(nav, "WithinOwnerFollowBand", body), "settled 10px above owner");
                        body.Bottom = goal - new Vector2(18, 12);
                        Require(!(bool)Call(nav, "WithinOwnerFollowBand", body), "12px above still needs descent");
                        body.Bottom = goal - new Vector2(18, -10);
                        Require(!(bool)Call(nav, "WithinOwnerFollowBand", body), "10px below still needs ascent");
                        body.Bottom = start;
                    }
                }
                if (!wall && rise == 0 && !overlapPlatform)
                {
                    // The explicit one-tile distance is intentionally shorter
                    // than this pair's valid spacing. It remains independent.
                    settings = settings.Clone();
                    settings.AutoTeleportDistanceEnabled = true;
                    settings.AutoTeleportDistanceTiles = 1;
                    Require((bool)Call(host, "SetBehavior", profile.Id, settings), "enable the one-tile distance threshold");
                    for (int i = 0; i < 119; i++) run.Step();
                    Require(run.NativeRelocations == 0, "distance must remain far for two full seconds");
                    run.Step();
                    Require(run.NativeRelocations == 1 && (bool)Get(run.Actor, "LastRecallWasAutomatic"),
                        "distance recall must still trigger for a settled hover");
                }
                Console.WriteLine($"NAV hover recall wall={wall} overlap={overlapPlatform} teleports={run.NativeRelocations} feet={body.Bottom}");
                human.mount.Dismount(human);
                for (int i = 0; i < 90 && !OnFloor(human, wall ? 71 : 97); i++) run.Step();
            }
        }
    }
}
