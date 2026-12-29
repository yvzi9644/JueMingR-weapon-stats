using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void FlightMounts(object context, object host, object profiles, Player human)
        {
            var failures = new List<Exception>();
            bool stairFall = human.stairFall;
            void Check(Action run)
            {
                try { run(); }
                catch (Exception error) when (CaseFailure(error)) { failures.Add(error); }
                finally
                {
                    if (human.mount.Active) human.mount.Dismount(human);
                    human.stairFall = stairFall;
                }
            }

            // Native 1.4.6.2 dry, unlimited hover forms. Include an already
            // mounted Drill without asking automatic equipment to select it.
            foreach (int item in new[] { ItemID.WitchBroom, ItemID.CosmicCarKey, ItemID.ShrimpyTruffle,
                ItemID.PirateShipMountItem, ItemID.DrillContainmentUnit, ItemID.BatMountItem, ItemID.EnchantedPixieDust })
            {
                // A dry Fishron and the pirate ship need longer input to
                // move the owner at least 12px away from a settled follower.
                int length = item == ItemID.ShrimpyTruffle || item == ItemID.PirateShipMountItem ? 13 : 10;
                Check(() => HoverNudge(context, host, profiles, human, item, length));
                Check(() => HoverNudge(context, host, profiles, human, item, -length));
            }
            Check(() => HoverNudge(context, host, profiles, human, ItemID.WitchBroom, 14));
            Check(() => HoverNudge(context, host, profiles, human, ItemID.WitchBroom, 10, high: true));
            Check(() => HoverNudge(context, host, profiles, human, ItemID.CosmicCarKey, 14, mixed: true));
            Check(() => CheckHoverEligibility(context, host, profiles, human));
            foreach (int item in new[] { ItemID.ScalyTruffle, ItemID.ReindeerBells, ItemID.QueenSlimeMountSaddle, ItemID.HoneyedGoggles })
            {
                Check(() => FiniteFlight(context, host, profiles, human, item, 8, FlightSource.Equipped));
                Check(() => FiniteFlight(context, host, profiles, human, item, 14, FlightSource.Riding));
                if (item == ItemID.ScalyTruffle || item == ItemID.ReindeerBells)
                {
                    Check(() => FiniteFlight(context, host, profiles, human, item, 8, FlightSource.Player));
                    Check(() => FiniteFlight(context, host, profiles, human, item, 14, FlightSource.Player));
                }
            }
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ScalyTruffle, 8, FlightSource.Player, roof: true));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ScalyTruffle, 8, FlightSource.Riding, roof: true));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ScalyTruffle, 8, FlightSource.Inventory));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.VelociraptorMountItem, 8, FlightSource.Riding));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ScalyTruffle, 8, FlightSource.Player, landing: FlightLanding.NearLip));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ScalyTruffle, 8, FlightSource.Riding, landing: FlightLanding.NearLip));
            Check(() => FiniteFlight(context, host, profiles, human, ItemID.ReindeerBells, 14, FlightSource.Equipped, landing: FlightLanding.FarLipLeft));
            foreach (int item in new[] { ItemID.ScalyTruffle, ItemID.WitchBroom })
            {
                Check(() => FlightTakeoff(context, host, profiles, human, item, FlightSource.Player));
                Check(() => FlightTakeoff(context, host, profiles, human, item, FlightSource.Riding,
                    inset: item == ItemID.WitchBroom));
                Check(() => FlightTakeoff(context, host, profiles, human, item, FlightSource.Equipped,
                    mirror: item == ItemID.ScalyTruffle));
            }
            Check(() => FlightTakeoff(context, host, profiles, human, ItemID.WitchBroom, FlightSource.Equipped, blocked: true));
            Check(() => FlightTakeoff(context, host, profiles, human, ItemID.ScalyTruffle, FlightSource.Riding, restricted: true));
            foreach (int item in new[] { ItemID.HoneyedGoggles, ItemID.QueenSlimeMountSaddle, ItemID.ShrimpyTruffle,
                ItemID.BatMountItem, ItemID.WitchBroom })
                Check(() => RestrictedFlight(context, host, profiles, human, item, FlightBarrier.Overhead));
            foreach (int item in new[] { ItemID.ScalyTruffle, ItemID.ReindeerBells, ItemID.QueenSlimeMountSaddle })
                Check(() => RestrictedFlight(context, host, profiles, human, item, FlightBarrier.Side));
            Check(() => RestrictedFlight(context, host, profiles, human, ItemID.HoneyedGoggles, FlightBarrier.Level));
            foreach (ushort surface in new[] { TileID.Stone, TileID.Platforms })
                Check(() => HoverToFoot(context, host, profiles, human, surface));
            Check(() => HoverToFoot(context, host, profiles, human, TileID.Platforms, edge: true));
            Check(() => HoverRecall(context, host, profiles, human, false, overlapPlatform: true));
            foreach (int direction in new[] { -1, 1 })
                foreach (bool companion in new[] { false, true })
                {
                    foreach (var scene in new[] { FlightDoor.Platforms, FlightDoor.Shaft, FlightDoor.FarPlatform })
                        Check(() => FlyingDoorPassage(context, host, profiles, human, direction, companion, scene));
                    Check(() => FlyingDoorPassage(context, host, profiles, human, direction, companion, FlightDoor.TallGate, ItemID.CosmicCarKey));
                    Check(() => FlyingDoorPassage(context, host, profiles, human, direction, companion, FlightDoor.Platforms, ItemID.BatMountItem));
                    if (companion)
                        foreach (var scene in new[] { FlightDoor.MustDismount, FlightDoor.PlatformDismount })
                            Check(() => FlyingDoorPassage(context, host, profiles, human, direction, true, scene, ItemID.CosmicCarKey));
                }
            if (failures.Count != 0) throw new AggregateException(failures);
        }

        private static void CheckHoverEligibility(object context, object host, object profiles, Player human)
        {
            var goal = new Vector2(RoomX(75), 70 * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "hover-eligibility", goal, goal,
                () => PlaceFixtureStrip(43, 129, 97, TileID.Stone)))
            {
                var body = run.Body;
                var geometry = NavigationType(host.GetType().Assembly, "CompanionMobilityGeometry");
                var stable = geometry.GetMethod("StableHoverNear", ReflectionMembers);
                // The same clear, motionless instant at a jump apex must not
                // count as a sustainable arrival on limited or water-only mounts.
                foreach (int mount in new[] { MountID.UFO, MountID.Bee, MountID.QueenSlime, MountID.Rudolph,
                    MountID.Pigron, MountID.LavaShark, MountID.DarkMageBook, MountID.Velociraptor })
                {
                    body.mount.SetMount(mount, body);
                    body.Bottom = goal;
                    body.velocity = Vector2.Zero;
                    Require(body.mount.Active && body.mount.Type == mount && !body.wet && body.wingsLogic == 0,
                        "original dry, wingless rider for " + mount);
                    bool accepted = (bool)stable.Invoke(null, new object[] { body, goal, true });
                    Require(accepted == (mount == MountID.UFO), "distinguish an apex from unlimited hover " + mount);
                    body.mount.Dismount(body);
                }
            }
        }

        // A native dismount changes the goal from matching centers in air
        // to matching the owner's support. A broom ignores platforms, but
        // the on-foot owner above that same platform does not.
        private static void HoverToFoot(object context, object host, object profiles, Player human, ushort surface, bool edge = false)
        {
            const int floor = 76;
            var goal = new Vector2(RoomX(75), (floor - 1) * 16);
            var start = goal - new Vector2(18, 0);
            using (var run = new NativeFollowWorld(context, host, profiles, human, $"foot-{surface}-{edge}", start, goal, () =>
                {
                    // At x=1208 the owner's leftmost two pixels land on
                    // column 74 even with no tile under the center.
                    PlaceFixtureStrip(43, edge ? 74 : 129, floor, surface);
                    PlaceFixtureStrip(43, 129, floor + 15, TileID.Stone);
                }))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.WitchBroom);
                body.mount.SetMount(MountID.WitchBroom, body);
                body.Bottom = start;
                human.mount.SetMount(MountID.WitchBroom, human);
                human.Bottom = goal;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                Require((bool)Call(host, "SetBehavior", profile.Id, NativeCompanionAutoTeleportChecks.Preferences()),
                    "enable blocked automatic recall before changing support");
                var nav = Navigator(run.Actor);
                for (int i = 0; i < 90; ++i) run.Step();
                Require((bool)Call(nav, "WithinOwnerFollowBand", body) && body.mount.Active, "start settled above support");
                human.mount.Dismount(human);
                float deepest = body.Bottom.Y;
                int stable = 0;
                for (int i = 0; i < 180; ++i)
                {
                    run.Step();
                    deepest = Math.Max(deepest, body.Bottom.Y);
                    stable = (bool)Call(nav, "WithinOwnerFollowBand", body) &&
                        Math.Abs(body.velocity.Y) <= .01f && Math.Abs(body.velocity.X) <= .01f ? stable + 1 : 0;
                }
                Console.WriteLine($"NAV flight-foot surface={surface} edge={edge} owner={human.Bottom} feet={body.Bottom} " +
                    $"deepest={deepest} stable={stable} mounted={body.mount.Active} teleports={run.NativeRelocations}");
                Require(OnFloor(human, floor) && deepest <= floor * 16 + .1f && stable >= 120 && run.NativeRelocations == 0,
                    "an owner landing one tile below must not cause a fall through the floor or a recall");
            }
        }

        // A final pose alone also passes after an erroneous dive to the floor,
        // dismount and remount. Bound the whole path by the owner's actual
        // native travel plus the ordinary airborne arrival tolerance.
        private static void HoverNudge(object context, object host, object profiles, Player human,
            int item, int input, bool high = false, bool mixed = false)
        {
            var goal = new Vector2(RoomX(75), (high ? 48 : 70) * 16);
            var start = goal - new Vector2(18, 0);
            var source = new Item(item);
            int mount = source.mountType;
            int ownerMount = mixed ? MountID.WitchBroom : mount;
            string name = $"nudge-{mount}-{input}-{high}";
            using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, goal,
                () => PlaceFixtureStrip(43, 129, high ? 115 : 97, TileID.Stone)))
            {
                var body = run.Body;
                body.miscEquips[3] = source;
                body.mount.SetMount(mount, body);
                human.mount.SetMount(ownerMount, human);
                human.Bottom = goal;
                body.Center = human.Center - new Vector2(18, 0);
                var settings = NativeCompanionAutoTeleportChecks.Preferences();
                settings.AutoTeleportBlockedSeconds = 5;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                Require((bool)Call(host, "SetBehavior", profile.Id, settings), "enable blocked recall for " + name);
                var nav = Navigator(run.Actor);
                for (int i = 0; i < 90; i++) run.Step();
                Require((bool)Call(nav, "WithinOwnerFollowBand", body) && body.mount.Active && human.mount.Active &&
                    Math.Abs(body.Center.Y - human.Center.Y) < .1f, "hover together before owner input " + name);
                float origin = human.Center.Y, lowest = origin, highest = origin;
                bool riding = true, pressed = false, braking = false;
                int stable = 0;
                for (int tick = 0; tick < 400; tick++)
                {
                    run.Step(down: tick < input, up: tick < -input);
                    riding &= body.mount.Active && body.mount.Type == mount && human.mount.Active && human.mount.Type == ownerMount;
                    lowest = Math.Max(lowest, body.Center.Y);
                    highest = Math.Min(highest, body.Center.Y);
                    bool toward = input > 0 ? body.controlDown : body.controlUp;
                    pressed |= toward;
                    braking |= pressed && !toward && Math.Abs(body.velocity.Y) > .01f;
                    stable = (bool)Call(nav, "WithinOwnerFollowBand", body) && Math.Abs(body.velocity.Y) <= .01f &&
                        Math.Abs(body.velocity.X) <= .01f && !body.controlDown && !body.controlUp ? stable + 1 : 0;
                }
                float travel = human.Center.Y - origin;
                float overshoot = Math.Max(lowest - Math.Max(origin, human.Center.Y), Math.Min(origin, human.Center.Y) - highest);
                Console.WriteLine($"NAV {name} ownerDy={travel:F2} excursion={overshoot:F2} stillRiding={riding} " +
                    $"pressed={pressed} braking={braking} stable={stable} dy={body.Center.Y - human.Center.Y:F2} teleports={run.NativeRelocations}");
                // The ordinary one-second blocked return can be enabled.
                // Arrive before that window, then stay put beyond the longer
                // recall timeout instead of evaluating a single final frame.
                Require(travel * Math.Sign(input) >= 12 && pressed && braking && riding && overshoot < 12 &&
                    stable >= 340 && !body.dead && run.NativeRelocations == 0 &&
                    (long)Get(Get(run.Actor, "AutoTeleport"), "blockedUpdates") == 0,
                    "small native owner movement must settle in flight without a landing detour: " + name);
            }
        }
    }
}
