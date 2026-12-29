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
        // These scenes have one stationary owner, no new registrations or
        // equipment changes. Only a completed trip may interrupt the cadence.
        internal sealed class FacilityWork
        {
            private readonly object nav;
            private int surveys, switches, circuits, portals, landings, minGap = int.MaxValue;
            private int last = -1;
            internal FacilityWork(object actor) { nav = Navigator(actor); }

            internal void Sample(int tick, bool idle = false)
            {
                int survey = (int)Get(nav, "FacilitySurveys");
                int cells = (int)Get(nav, "FacilitySwitchCells");
                int traces = (int)Get(nav, "FacilityCircuits");
                int slots = (int)Get(nav, "FacilityPortalSlots");
                int pairs = (int)Get(nav, "FacilityPylonPairs");
                int previews = (int)Get(nav, "FacilityPortalLandings");
                int registered = Main.PylonSystem?.Pylons?.Count ?? 0;
                Require(survey >= 0 && survey <= 1 && cells >= 0 && cells <= 11 * 15 &&
                    traces >= 0 && traces <= 2 && slots >= 0 && slots <= 256 * 2 &&
                    previews >= 0 && previews <= 4 && pairs >= 0 && pairs <= registered * registered,
                    $"facility work is bounded per actor update: {survey}/{cells}/{traces}/{slots}/{pairs}/{previews}");
                Require(!idle || survey == 0 && cells == 0 && traces == 0 && slots == 0 && pairs == 0 && previews == 0,
                    "a disabled follower or one settled beside the owner cannot poll transport");
                if (survey > 0)
                {
                    if (last >= 0) minGap = Math.Min(minGap, tick - last);
                    last = tick;
                    surveys++;
                }
                switches = Math.Max(switches, cells);
                circuits = Math.Max(circuits, traces);
                portals = Math.Max(portals, slots);
                landings = Math.Max(landings, previews);
            }

            internal void Verify(string name, bool portal = false, bool wired = false, bool landing = false)
            {
                Console.WriteLine($"FACILITY WORK {name} surveys={surveys} gap={(last < 0 || surveys == 1 ? -1 : minGap)} " +
                    $"switchCells={switches} circuits={circuits} portalSlots={portals} landings={landings}");
                Require(surveys > 0 && minGap >= 15 && (portal ? portals > 0 : portals == 0) &&
                    (!landing || landings > 0) && (portal || landings == 0) &&
                    (wired ? circuits > 0 : circuits == 0) && (portal || switches > 0),
                    "native facility surveys use the expected tables and cadence for " + name);
            }
        }

        private static void EmptyFacilityRoad(object context, object host, object profiles, Player human)
        {
            const int floor = 80;
            var start = new Vector2(RoomX(60), floor * 16);
            var goal = new Vector2(RoomX(109), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "empty-road",
                start, goal, () => Fill(24, 135, floor, TileID.Stone)))
            {
                var work = new FacilityWork(run.Actor);
                var body = run.Body;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                void Follow(bool enabled) => Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior
                    { Follow = enabled, AttackEnabled = false, HealthRecoveryEnabled = false }), "switch ordinary Follow");
                Follow(false);
                for (int tick = 0; tick < 60; tick++)
                {
                    run.Step();
                    work.Sample(tick, true);
                    Require(Vector2.Distance(body.Bottom, start) < 2, "disabled Follow remains at its initial support");
                }
                Follow(true);
                int steady = 0;
                for (int tick = 60; tick < 600 && steady < 60; tick++)
                {
                    run.Step();
                    work.Sample(tick, steady > 0);
                    steady = OnFloor(body, floor) && Math.Abs(body.Bottom.X - goal.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) < .25f ? steady + 1 : 0;
                }
                work.Verify("empty-road");
                Require(steady == 60 && run.NativeRelocations == 0 && !body.dead, "an empty road still ends with ordinary stable Follow");
            }
        }
    }
}
