using System;
using System.Runtime.ExceptionServices;
using JueMingR.Platform.Companions;
using JueMingR.Testing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.FishDropRules;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void HandoffRegression(object context, object host, object profiles, Player human)
        {
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            NativeQuickItemChecks.Until(() => { Call(host, "Update", 0UL); return (bool)Get(current.GetValue(null), "Ready"); });
            var before = current.GetValue(null);
            // Each scenario owns and retires its real actor. Keep all the
            // independent business failures without masking fixture faults.
            ExceptionDispatchInfo first = null;
            void Check(string name, Action run)
            {
                try { run(); }
                catch (BusinessAssertionException failure)
                {
                    Console.WriteLine("HANDOFF FAILURE " + name + ": " + failure);
                    if (first == null) first = ExceptionDispatchInfo.Capture(failure);
                }
                finally { current.SetValue(null, before); }
            }
            Check("air", () => AirRecovery(host, profiles, human));
            Check("chair", () => FishingHandoff(host, profiles, human, false));
            Check("rat", () => FishingHandoff(host, profiles, human, true));
            Check("prediction", () => PendingFooting(host, profiles, human));
            first?.Throw();
            Console.WriteLine("NAV handoffs PASS low-air, restricted-seat, compact-fishing, shared prediction and corrections");
        }

        private static void AirRecovery(object host, object profiles, Player human)
        {
            const int floor = 95, surface = 76;
            using (var run = new Scenario(host, profiles, human, "air-swim", RoomX(60), floor, () =>
            {
                Fill(40, 90, floor, TileID.Stone);
                for (int y = surface; y < floor; y++)
                    for (int x = 40; x < 90; x++) Main.tile[x, y].liquid = byte.MaxValue;
            }, ItemID.Flipper))
            {
                var body = run.Body;
                Require(body.accFlipper && body.wet && !body.merman, "a submerged flipper-only companion");
                body.breath = body.breathMax / 3 - 1;
                // Keep the owner on the bottom. Ordinary follow would have
                // no reason to ascend, even if a jump started by accident.
                int strokes = 0;
                bool held = false;
                for (int tick = 0; tick < 160 && body.breath < body.breathMax / 3; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.controlJump && !held) strokes++;
                    held = body.controlJump;
                }
                Require(strokes >= 2 && body.breath >= body.breathMax / 3 && body.position.Y <= surface * 16 && !body.dead,
                    $"native air recovery must release and renew a stroke: jumps={strokes} breath={body.breath} feet={body.Bottom}");
            }
        }

        private static void FishingHandoff(object host, object profiles, Player human, bool compact)
        {
            const int x = 60, floor = 80;
            PublishZone(host, x, floor - 2, x, floor - 1, compact ? "None" : "Interact");
            var pool = new Rectangle((x + 4) * 16, (floor + 3) * 16, 11 * 16, 21 * 16);
            using (var run = new Scenario(host, profiles, human, compact ? "rat-bank" : "seat-bank", RoomX(x), floor, () =>
            {
                Fill(40, x + 2, floor, TileID.Stone);
                for (int i = x + 4; i < x + 15; i++)
                    for (int y = floor + 3; y < floor + 24; y++) Main.tile[i, y].liquid = byte.MaxValue;
            }))
            {
                var body = run.Body;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                var seats = Main.sittingManager;
                var drops = Main.FishDropsDB;
                var chum = Main.instance.ChumBucketProjectileHelper;
                Main.sittingManager = new AnchoredEntitiesCollection();
                try
                {
                    Main.FishDropsDB = new FishDropRuleList();
                    new GameContentFishDropPopulator(Main.FishDropsDB).Populate();
                    Main.instance.ChumBucketProjectileHelper = new ChumBucketProjectileHelper();
                    body.inventory[0] = new Item(ItemID.WoodFishingPole);
                    body.inventory[55] = new Item(ItemID.Worm) { stack = 30 };
                    if (compact)
                    {
                        body.inventory[24] = new Item(ItemID.RatMountItem);
                        body.mount.SetMount(MountID.Rat, body);
                        Require(body.mount.Active && body.height == 14, "native compact body before handoff");
                    }
                    else
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            var tile = Main.tile[x, floor - 2 + i];
                            tile.active(true); tile.type = TileID.Chairs; tile.frameX = 18; tile.frameY = (short)(i * 18);
                        }
                        human.controlLeft = human.controlRight = human.controlJump = human.controlUp = human.controlDown = false;
                        human.Bottom = new Vector2(RoomX(x) - 8, floor * 16);
                        human.sitting.SitDown(human, x, floor - 1);
                        Require(human.sitting.isSitting, "real owner sitting before capture");
                    }
                    Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true), "manual fishing starts on the active actor");
                    var activity = Get(run.Actor, "Fishing");
                    if (!compact)
                    {
                        Require(GetOptional(activity, "Seat") != null, "capture the genuine chair");
                        human.sitting.SitUp(human, multiplayerBroadcast: false);
                    }
                    Projectile wet = null;
                    for (int i = 0; i < 360 && wet == null; i++)
                    {
                        Main.sittingManager.ClearPlayerAnchors();
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "Update", (ulong)Main.GameUpdateCount);
                        NativeCompanionFishingLineChecks.UpdateActorsAndProjectiles(body);
                        Require(!(bool)Get(run.Actor, "Faulted"), "native fishing handoff failed: " + GetOptional(run.Actor, "TerminalFailure"));
                        wet = NativeCompanionFishingLineChecks.WetBobber(body);
                    }
                    Require(ReferenceEquals(Get(run.Actor, "Fishing"), activity) && !body.mount.Active && !body.noItems &&
                        !body.sitting.isSitting && GetOptional(activity, "Seat") == null && (bool)Get(activity, "Hold") &&
                        !(bool)Get(activity, "SeatPending") && wet != null && wet.Hitbox.Intersects(pool),
                        $"standing fishing must be available after handoff: compact={compact} status={GetOptional(activity, "Status")} feet={body.Bottom}");
                    Console.WriteLine($"NAV fishing compact={compact} standing={body.Bottom} native wet bobber={(int)wet.key} hitbox={wet.Hitbox} pool={pool}");
                }
                finally
                {
                    if (human.sitting.isSitting) human.sitting.SitUp(human, multiplayerBroadcast: false);
                    Main.sittingManager = seats;
                    Main.FishDropsDB = drops;
                    Main.instance.ChumBucketProjectileHelper = chum;
                }
            }
        }
    }
}
