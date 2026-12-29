using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void Agility(object host, object profiles, Player human)
        {
            var field = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(field.GetValue(null), "Ready"); });
            var saved = field.GetValue(null);
            try
            {
                PublishZone(host, 0, 0, 0, 0, "None");
                bool all = ClimbBank(host, profiles, human, ItemID.CloudinaBottle, 9);
                all &= ClimbBank(host, profiles, human, ItemID.BundleofBalloons, 42);
                all &= ClimbBank(host, profiles, human, ItemID.RocketBoots, 13);
                all &= ClimbBank(host, profiles, human, ItemID.CreativeWings, 18);
                all &= ClimbBank(host, profiles, human, ItemID.TigerClimbingGear, 18);
                all &= ClimbBank(host, profiles, human, ItemID.GrapplingHook, 31);
                all &= Sprint(host, profiles, human, false);
                all &= Sprint(host, profiles, human, true);
                all &= ClimbBank(host, profiles, human, ItemID.CloudinaBottle, 9, upper: true);
                all &= ClimbBank(host, profiles, human, ItemID.RocketBoots, 12, upper: true);
                all &= ClimbBank(host, profiles, human, ItemID.GrapplingHook, 13, upper: true);
                all &= ClimbBank(host, profiles, human, ItemID.GrapplingHook, 28, renew: true);
                all &= Sprint(host, profiles, human, false, ItemID.CloudinaBottle);
                all &= Sprint(host, profiles, human, false, ItemID.RocketBoots);
                all &= FlyingDash(host, profiles, human);
                all &= ControlledLane(host, profiles, human, false);
                all &= ControlledLane(host, profiles, human, true);
                Require(all, "Follow uses the equipped mobility, clears each bank or gap and lands beside the owner");
            }
            finally { field.SetValue(null, saved); }
        }

        // No planner calls or synthetic movement inputs. The only extra
        // native pass missing from Scenario is the spawned hook's Update.
        private static bool ClimbBank(object host, object profiles, Player human, int item, int rows, bool upper = false, bool renew = false)
        {
            const int floor = 106;
            int high = floor - rows;
            bool grapple = item == ItemID.GrapplingHook;
            string name = (upper ? "deck" : "rise") + $"-{item}-{rows}";
            using (var run = new Scenario(host, profiles, human, name, RoomX(74), floor, () =>
            {
                Fill(16, 140, floor, TileID.Stone);
                if (upper) Fill(68, 105, high, TileID.Platforms);
                else for (int y = high; y < floor; y++) Fill(80, 132, y, TileID.Stone);
            }, grapple ? 0 : item))
            {
                var body = run.Body;
                var mobility = Get(run.Actor, "Mobility");
                var hookItem = new Item(ItemID.GrapplingHook);
                bool prior = Main.projHook[hookItem.shoot];
                try
                {
                    if (grapple)
                    {
                        Main.projHook[hookItem.shoot] = ContentSamples.ProjectilesByType[hookItem.shoot].aiStyle == 7;
                        body.miscEquips[4] = hookItem;
                        if (renew) body.armor[3] = new Item(ItemID.CloudinaBottle);
                    }
                    if (item == ItemID.CreativeWings) body.armor[4] = new Item(ItemID.RocketBoots);
                    for (int i = 0; i < 3; i++) run.StepOwner(Vector2.Zero);
                    human.Bottom = new Vector2(RoomX(upper ? (item == ItemID.RocketBoots ? 81 : 74) : 101), high * 16);
                    int extra = 0, attaches = 0, drops = 0, wall = 0, settled = 0, tick = 0;
                    bool spent = false;
                    bool replenished = false, firedAgain = false;
                    int peak = 0, hooksFired = 0;
                    float gain = 0f;
                    for (; tick < 440 && settled < 12; tick++)
                    {
                        var before = body.Bottom;
                        int jumps = (int)Get(Get(mobility, "Observed"), "ExtraJumps");
                        bool sliding = body.sliding;
                        run.StepOwner(Vector2.Zero);
                        Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32, "native movement only through the bank");
                        if (grapple && GetOptional(mobility, "Hook") is Projectile hook && hook.active)
                        {
                            Require(hook.owner == body.whoAmI, "only this actor's real hook can advance");
                            bool pulled = hook.ai[0] == 2;
                            int previous = Main.ProjectileUpdateLoopIndex;
                            try { Main.ProjectileUpdateLoopIndex = hook.whoAmI; hook.Update(hook.whoAmI); }
                            finally { Main.ProjectileUpdateLoopIndex = previous; }
                            if (!pulled && hook.ai[0] == 2) attaches++;
                        }
                        if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility)) drops++;
                        if ((uint)Get(mobility, "Started") == Main.GameUpdateCount && Get(mobility, "Action").ToString() == "Hook") hooksFired++;
                        if (renew && extra > 0 && attaches > 0 && body.canJumpAgain_Cloud && !OnFloor(body, floor)) replenished = true;
                        if (replenished && !body.canJumpAgain_Cloud && body.controlJump && drops > 0) firedAgain = true;
                        peak = Math.Max(peak, Convert.ToInt32(GetOptional(Navigator(run.Actor), "AgilityCells")));
                        if (jumps > (int)Get(Get(mobility, "Observed"), "ExtraJumps") && body.controlJump) extra++;
                        if (sliding && body.controlJump && body.velocity.Y < 0) wall++;
                        spent |= item == ItemID.RocketBoots ? body.rocketDelay > 0 : body.wingTime > body.wingTimeMax && body.rocketTime == 0;
                        gain = Math.Max(gain, floor * 16 - body.Bottom.Y);
                        settled = OnFloor(body, high) && Math.Abs(body.Center.X - human.Center.X) < 50 ? settled + 1 : 0;
                        if ((int)Get(Navigator(run.Actor), "routeJobId") >= 0) System.Threading.Thread.Sleep(1);
                    }
                    Console.WriteLine($"AGILITY bank item={item} rows={rows} ticks={tick} feet={body.Bottom} gain={gain} extra={extra} " +
                        $"boost={spent} wall={wall} hooks={hooksFired}/{attaches}/{drops} renew={replenished}/{firedAgain} settled={settled} peak={peak}");
                    Require(peak <= 1024, "bounded bank scan");
                    bool used = renew ? replenished && firedAgain :
                        grapple ? attaches >= (upper ? 1 : 2) && drops >= (upper ? 1 : 2) :
                        item == ItemID.CloudinaBottle ? extra >= 1 : item == ItemID.BundleofBalloons ? extra >= 2 :
                        item == ItemID.TigerClimbingGear ? wall >= 2 : spent;
                    return used && settled == 12;
                }
                finally { Main.projHook[hookItem.shoot] = prior; }
            }
        }

        private static bool Sprint(object host, object profiles, Player human, bool carpet, int boost = 0)
        {
            const int floor = 90;
            bool gap = carpet || boost != 0;
            using (var run = new Scenario(host, profiles, human, $"run-{carpet}-{boost}", RoomX(48), floor, () =>
            {
                Fill(24, gap ? 59 : 130, floor, TileID.Stone);
                if (gap) { Fill(carpet ? 79 : 70, 130, floor, TileID.Stone); Fill(24, 130, floor + 10, TileID.Stone); }
            }, boost != 0 ? boost : carpet ? ItemID.FlyingCarpet : ItemID.Tabi))
            {
                var body = run.Body;
                human.Bottom = new Vector2(RoomX(98), floor * 16);
                bool used = false, fell = false;
                int settled = 0;
                for (int tick = 0; tick < 410 && settled < 12; tick++)
                {
                    var before = body.Bottom;
                    run.StepOwner(tick < 40 ? Vector2.UnitX : Vector2.Zero);
                    Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32, "sprint uses actual motion");
                    used |= boost == ItemID.CloudinaBottle ? body.isPerformingJump_Cloud :
                        boost == ItemID.RocketBoots ? body.rocketDelay > 0 :
                        carpet ? body.carpetTime > 0 && body.carpetFrame >= 0 : body.controlDash && body.dashDelay < 0 && body.velocity.X > 12;
                    fell |= body.Bottom.Y > floor * 16 + 8;
                    settled = OnFloor(body, floor) && Math.Abs(body.Center.X - human.Center.X) < 50 ? settled + 1 : 0;
                }
                Console.WriteLine($"AGILITY sprint carpet={carpet} boost={boost} used={used} fell={fell} settled={settled} feet={body.Bottom}");
                return used && !fell && settled == 12;
            }
        }

        // A distant body-sized mark on a fast trajectory must prevent the
        // original impulse. Removing the mark or adding a real accessory
        // changes this same pursuit without resetting the actor's position.
        private static bool ControlledLane(object host, object profiles, Player human, bool denied)
        {
            const int floor = 95;
            using (var run = new Scenario(host, profiles, human, $"run-zone-{denied}", RoomX(117), floor,
                () => Fill(18, 135, floor, TileID.Stone), denied ? ItemID.Tabi : 0))
            {
                var body = run.Body;
                if (denied) PublishZone(host, 98, 50, 98, floor - 1, "Move");
                human.Bottom = new Vector2(RoomX(42), floor * 16);
                int launch = -1, peak = 0, settled = 0;
                for (int i = 0; i < 420 && settled < 12; i++)
                {
                    if (i == 48)
                    {
                        if (denied) PublishZone(host, 0, 0, 0, 0, "None");
                        else body.armor[3] = new Item(ItemID.Tabi);
                    }
                    var before = body.Bottom;
                    run.StepOwner(Vector2.Zero);
                    Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32, "no relocation past a lane restriction");
                    int work = Convert.ToInt32(GetOptional(Navigator(run.Actor), "AgilityCells"));
                    if (i < 48)
                    {
                        if (denied) Require(body.Left.X >= 99 * 16, "do not enter a marked dash corridor");
                        else Require(work == 0, "no special terrain scan without equipment");
                        Require(!body.controlDash && body.dashDelay >= 0, "no unavailable or unsafe impulse");
                    }
                    peak = Math.Max(peak, work);
                    if (launch < 0 && body.controlDash && body.velocity.X < -12f && body.dashDelay < 0) launch = i;
                    settled = OnFloor(body, floor) && Math.Abs(body.Center.X - human.Center.X) < 50 ? settled + 1 : 0;
                }
                Console.WriteLine($"AGILITY lane blocked={denied} dash={launch} settled={settled} peak={peak}");
                return launch >= 48 && settled == 12 && peak > 0 && peak <= 1024;
            }
        }

        private static bool FlyingDash(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "wing-dash", RoomX(41), 99, () =>
            {
                Fill(18, 134, 99, TileID.Stone);
                Fill(47, 47, 94, TileID.Stone);
                Fill(90, 126, 80, TileID.Stone);
            }, ItemID.AngelWings))
            {
                var body = run.Body;
                body.armor[4] = new Item(ItemID.EoCShield);
                human.Bottom = new Vector2(RoomX(98), 80 * 16);
                bool impulse = false, removed = false, continued = false;
                int settled = 0;
                for (int i = 0; i < 400 && settled < 12; i++)
                {
                    var before = body.Bottom;
                    float fuel = body.wingTime;
                    run.StepOwner(i < 90 ? Vector2.UnitX : Vector2.Zero);
                    Require(!body.dead && Vector2.Distance(before, body.Bottom) < 32, "combined impulse stays native");
                    impulse |= before.Y < 94 * 16 && body.controlDash && body.dashDelay < 0 && body.velocity.X > 10 &&
                        body.wingTime < fuel && body.controlJump;
                    if (impulse && !removed && body.dashDelay >= 0)
                    {
                        body.inventory[43] = body.armor[4];
                        body.armor[4] = new Item();
                        removed = true;
                    }
                    if (removed && body.dashType == 0 && body.controlJump && body.wingTime < fuel && !body.controlDash) continued = true;
                    settled = OnFloor(body, 80) && Math.Abs(body.Center.X - human.Center.X) < 50 ? settled + 1 : 0;
                }
                Console.WriteLine($"AGILITY wing dash={impulse} removed={removed} wing-only={continued} settled={settled} feet={body.Bottom}");
                return impulse && removed && continued && settled == 12;
            }
        }
    }
}
