using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        internal static void Transport(object context, object host, object profiles, Player human)
        {
            NativeCombatLiveContextChecks.InitializeMount();
            var field = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field.GetValue(null);
            try
            {
                PublishZone(host, 0, 0, 0, 0, "None");
                MountCatalog(host, human);
                CheckTransportSpace(host, profiles, human);
                bool ok = FollowMount(host, profiles, human, false);
                ok &= FollowMount(host, profiles, human, true);
                ok &= FollowMountRoof(host, profiles, human);
                ok &= FollowMountWater(host, profiles, human);
                ok &= FollowSwimmer(host, profiles, human, ItemID.NeptunesShell);
                ok &= FollowSwimmer(host, profiles, human, ItemID.Flipper);
                ok &= FollowSwimmer(host, profiles, human, 0);
                ok &= FollowRope(host, profiles, human);
                Terraria.Initializers.WingStatsInitializer.Load();
                ok &= FollowRope(host, profiles, human, shortWings: true);
                ok &= FollowRope(host, profiles, human, tall: true);
                ok &= FollowRope(host, profiles, human, shortWings: true, tall: true);
                ok &= FollowTunnel(host, profiles, human);
                ok &= FollowWolf(host, profiles, human);
                ok &= FollowGroundMountWithWings(host, profiles, human);
                ok &= FollowMountBank(host, profiles, human, false);
                ok &= FollowMountBank(host, profiles, human, true);
                ok &= FollowRail(host, profiles, human, false);
                ok &= FollowRail(host, profiles, human, true);
                ok &= FollowRail(host, profiles, human, false, elevated: true);
                ok &= FollowRail(host, profiles, human, false, elevated: true, turn: true);
                foreach (var mask in new[] { "None", "Interact", "Move" })
                {
                    ok &= AutomaticPulley(host, profiles, human, mask, false);
                    ok &= AutomaticPulley(host, profiles, human, mask, true);
                }
                ok &= AutomaticPulley(host, profiles, human, "NoRope", false);
                ok &= DescendRope(host, profiles, human, false);
                ok &= DescendRope(host, profiles, human, true);
                ok &= MovingTransfer(host, profiles, human, false);
                ok &= MovingTransfer(host, profiles, human, true);
                Require(ok, "native mount follow failed");
            }
            finally { field.SetValue(null, saved); }
        }

        private static void CheckTransportSpace(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "shape", RoomX(60), 95, () => Fill(40, 110, 95, TileID.Stone)))
            {
                var body = run.Body;
                var geometry = NavigationType(host.GetType().Assembly, "CompanionMobilityGeometry");
                var fits = AccessTools.Method(geometry, "MountFits");
                bool Fits(int id) => (bool)fits.Invoke(null, new object[] { body, id });
                int Cart() => (int)AccessTools.Method(geometry, "CartType").Invoke(null, new object[] { body });
                Require(Fits(MountID.UFO) && Fits(MountID.Rat) && Cart() == MountID.MinecartWood,
                    "an empty cart slot has original wooden cart access and both candidate sizes fit");
                body.unlockedSuperCart = body.enabledSuperCart = true;
                Require(Cart() < 0, "automatic cart attack cannot be requested by follow");
                body.unlockedSuperCart = false;
                body.miscEquips[2] = new Item(ItemID.DiggingMoleMinecart);
                Require(Cart() < 0, "an equipped mining cart cannot be requested by follow");
                var tile = Main.tile[60, 91];
                try
                {
                    Main.tile[60, 91] = null;
                    Require(!Fits(MountID.UFO), "unknown head cell bars a taller body");
                    Main.tile[60, 91] = tile;
                    PublishZone(host, 60, 91, 60, 91, "Move");
                    Require(!Fits(MountID.UFO) && Fits(MountID.Rat), "the added head cell is subject to movement restrictions");
                    Main.tile[60, 91] = new Tile();
                    Fill(60, 60, 91, TileID.Rope);
                    Require((bool)Call(MotionProbe(Navigator(run.Actor)), "RopeAt", 60, 91), "a visible rope is available before an interaction restriction");
                    PublishZone(host, 60, 91, 60, 91, "Interact");
                    Require(!(bool)Call(MotionProbe(Navigator(run.Actor)), "RopeAt", 60, 91), "interaction restrictions cannot serve as a pulley");
                }
                finally
                {
                    Main.tile[60, 91] = tile;
                    PublishZone(host, 0, 0, 0, 0, "None");
                }
            }
        }

        private static bool FollowGroundMountWithWings(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "ground-gear", RoomX(49), 86,
                () => Fill(38, 132, 86, TileID.Stone), Starboard))
            {
                var body = run.Body;
                var state = Get(run.Actor, "Mobility");
                body.inventory[27] = new Item(ItemID.SlimySaddle);
                var fast = body.inventory[31] = new Item(ItemID.BlessedApple);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                Require(body.wingsLogic > 0 && ((Array)Get(Get(state, "Observed"), "MountChoices")).Length == 2,
                    "both native mount sources and equipped wings are live before pursuit");
                human.Bottom = new Vector2(RoomX(75), 86 * 16);
                bool used = false, wrong = false;
                float peak = 0;
                int near = 0, longest = 0, turns = 0, side = 1;
                for (int tick = 0; tick < 300; tick++)
                {
                    if (human.Center.X > RoomX(108) && side > 0 || human.Center.X < RoomX(81) && side < 0)
                    { side = -side; turns++; }
                    run.StepOwner(new Vector2(side * 3f, 0));
                    if (body.mount.Active)
                    {
                        if (body.mount.Type == MountID.Unicorn)
                        {
                            used |= ReferenceEquals(GetOptional(state, "Source"), fast) && (int)Get(state, "SourceSlot") == 31;
                            peak = Math.Max(peak, Math.Abs(body.velocity.X));
                        }
                        else wrong = true;
                    }
                    near = used && Math.Abs(human.Center.X - body.Center.X) < 86 ? near + 1 : 0;
                    longest = Math.Max(near, longest);
                }
                Console.WriteLine($"NAV transport wing-ground unicorn={used} wrong={wrong} peak={peak} near={longest} turns={turns}");
                return used && !wrong && peak > 4.5f && longest >= 18 && turns > 0 &&
                    ReferenceEquals(fast, body.inventory[31]) && !body.dead;
            }
        }

        private static bool FollowWolf(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "wolf", RoomX(60), 95, () => Fill(40, 118, 95, TileID.Stone)))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.FuzzyCarrot);
                body.inventory[16] = new Item(ItemID.WolfMountItem);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                human.Bottom = new Vector2(RoomX(99), 95 * 16);
                int fast = 0;
                bool exit = false;
                for (int tick = 0; tick < 220; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.mount.Type == MountID.Wolf && body.velocity.X > 4 && !body.noItems) fast++;
                    if (!body.mount.Active && body.Center.X > RoomX(92) && OnFloor(body, 95)) { exit = true; break; }
                }
                Console.WriteLine($"NAV transport wolf fast={fast} exit={exit} feet={body.Bottom}");
                return fast > 5 && exit;
            }
        }

        private static bool FollowMountRoof(object host, object profiles, Player human)
        {
            // Same sloped roof as FollowRoof. The owner is directly above
            // the start and the first legitimate exit is behind the ridge.
            const int ground = 94, high = 71, ridge = 67, end = 86;
            using (var run = new Scenario(host, profiles, human, "fly-roof", RoomX(59), ground, () =>
            {
                Fill(26, 130, ground, TileID.Stone);
                Fill(25, ridge, high, TileID.Stone);
                for (int x = ridge + 1; x <= end; x++)
                {
                    int y = high + x - ridge;
                    Fill(x, x, y, TileID.Stone);
                    Main.tile[x, y].slope(1);
                }
            }))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.CosmicCarKey);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                human.Bottom = new Vector2(RoomX(60), high * 16);
                bool exit = false, arrived = false, premature = false;
                for (int tick = 0; tick < 1100; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.Center.X > RoomX(end)) exit = true;
                    if (!exit && body.mount.Active) premature = true;
                    if (exit && OnFloor(body, high) && body.Center.X < RoomX(65) && !body.mount.Active)
                    { arrived = true; break; }
                }
                Console.WriteLine($"NAV transport roof exit={exit} premature={premature} arrived={arrived} feet={body.Bottom}");
                return exit && arrived && !premature;
            }
        }

        private static bool FollowMountWater(object host, object profiles, Player human)
        {
            const int bottom = 95;
            using (var run = new Scenario(host, profiles, human, "swim", RoomX(60), bottom, () =>
            {
                Fill(40, 104, bottom, TileID.Stone);
                for (int y = bottom - 20; y < bottom; y++)
                    for (int x = 44; x <= 103; x++) Main.tile[x, y].liquid = byte.MaxValue;
            }))
            {
                var body = run.Body;
                body.inventory[16] = new Item(ItemID.SuperheatedBlood);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                human.Bottom = new Vector2(RoomX(72), (bottom - 10) * 16);
                int swim = 0;
                for (int tick = 0; tick < 150; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.mount.Type == MountID.LavaShark && body.mount.CanHover() && body.wet && body.velocity.Y < 0) swim++;
                    if (swim > 0 && body.Bottom.Y < (bottom - 8) * 16) break;
                }
                Console.WriteLine($"NAV transport water swim={swim} feet={body.Bottom} mount={body.mount.Type}");
                return swim > 0 && body.Bottom.Y < (bottom - 8) * 16;
            }
        }

        private static void MountCatalog(object host, Player body)
        {
            var state = NavigationType(host.GetType().Assembly, "CompanionMobilityState");
            var get = AccessTools.Method(state, "MountData");
            var project = AccessTools.Method(state, "MountSize");
            var budget = AccessTools.Method(state, "FlightBudget");
            int carts = 0, transforms = 0;
            for (int id = 0; id < MountID.Count; id++)
            {
                var data = (Mount.MountData)get.Invoke(null, new object[] { id });
                var size = (Vector2)project.Invoke(null, new object[] { body, body.DefaultSize, data });
                var ticks = (int)budget.Invoke(null, new object[] { body, id, data });
                var expected = id == MountID.Bat ? new Vector2(20, 18) : id == MountID.Pixie ?
                    new Vector2(8, 14) : id == MountID.Rat ? new Vector2(14, 14) : new Vector2(20, 42 + Mount.GetHeightBoost(id));
                Require(size == expected && data.runSpeed > 0 && data.acceleration > 0, "native shape and motion " + id);
                if (id == MountID.LavaShark || id == MountID.DarkMageBook)
                    Require(ticks == 0 && data.usesHover, "water-only and horizontal hover do not authorize dry ascent");
                if (id == MountID.QueenSlime || id == MountID.Bee)
                    Require(ticks == data.flightTimeMax && ticks > 0 && ticks < 10000, "finite mounts retain their own budgets");
                if (id == MountID.UFO || id == MountID.Pixie)
                    Require(ticks == 10000 && data.fatigueMax > 0, "a nonzero native fatigue table can still be ignored by Hover");
                if (MountID.Sets.Cart[id]) carts++;
                if (MountID.Sets.IsTransformationMount[id]) transforms++;
                Console.WriteLine($"NAV mount data id={id} box={size.X}x{size.Y} run={data.runSpeed} dashSpeed={data.dashSpeed} acc={data.acceleration} jump={data.jumpHeight}/{data.jumpSpeed} fly={data.flightTimeMax} hover={data.usesHover} fatigue={data.fatigueMax} ascent={ticks} swim={data.swimSpeed} wings={data.CanUseWings} hook={MountID.Sets.CanUseHooks[id]} dash={MountID.Sets.CanDash[id]} cart={MountID.Sets.Cart[id]} form={MountID.Sets.IsTransformationMount[id]} hands={!MountID.Sets.DontHoldItems[id]}");
            }
            Require(MountID.Count == 66 && carts == 27 && transforms == 5, "native 1.4.6.2 transport sets");
        }

        private static bool FollowMount(object host, object profiles, Player human, bool equipped)
        {
            const int floor = 95, top = 76;
            using (var run = new Scenario(host, profiles, human, "fly-" + equipped, RoomX(60), floor, () =>
            {
                Fill(40, 116, floor, TileID.Stone);
                Fill(69, 108, top, TileID.Stone);
            }))
            {
                var body = run.Body;
                if (equipped) body.miscEquips[3] = new Item(ItemID.CosmicCarKey);
                else
                {
                    body.miscEquips[3] = new Item(ItemID.FuzzyCarrot);
                    body.inventory[20] = new Item(ItemID.CosmicCarKey);
                }
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                human.Bottom = new Vector2(RoomX(80), top * 16);
                var navigator = Navigator(run.Actor);
                int mounted = 0, rise = 0, peak = 0;
                bool landed = false;
                for (int tick = 0; tick < 240; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    peak = Math.Max(peak, (int)Get(navigator, "TransportCells"));
                    if (body.mount.Active && body.mount.Type == MountID.UFO) mounted++;
                    if (body.controlUp && body.velocity.Y < 0) rise++;
                    if (mounted > 0 && !body.mount.Active && body.Bottom.X >= RoomX(70) && OnFloor(body, top))
                    { landed = true; break; }
                }
                Console.WriteLine($"NAV transport equipped={equipped} UFO={mounted} rise={rise} landed={landed} peak={peak} feet={body.Bottom} v={body.velocity} action={Get(Get(run.Actor, "Mobility"), "Action")}");
                return mounted > 0 && rise > 0 && landed && peak > 0 && peak <= 320;
            }
        }
    }
}
