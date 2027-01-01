using System;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static NPC offeredTarget;

        // Supply only the target observation to the existing mobility
        // consumer. No NPC attacks, target picker or weapon use are simulated.
        private static void OfferTarget(ref NPC __4) => __4 = offeredTarget;

        internal static void TacticalFollow(object host, object profiles, Player human)
        {
            const int floor = 80;
            using (var run = new Scenario(host, profiles, human, "stand-follow", RoomX(60), floor,
                () => Fill(30, 110, floor, TileID.Stone)))
            {
                var nav = Navigator(run.Actor);
                var body = run.Body;
                var patch = new Harmony("JueMingR.Tests.Companions.OfferedTarget");
                offeredTarget = new NPC { active = true, width = 32, height = 42 };
                offeredTarget.Center = body.Center + new Vector2(176, 0);
                float origin = body.Center.X;
                long progress = (long)Get(nav, "progressSequence");
                int right = 0, temporary = 0, hidden = 0;
                int slot = Array.FindIndex(Main.npc, npc => npc == null || !npc.active);
                Require(slot >= 0, "dodge fixture has one unused NPC slot");
                NPC original = Main.npc[slot];
                float displaced = 0;
                int jumped = 0, evaded = 0;
                try
                {
                    patch.Patch(Get(run.Actor, "Behavior").GetType().GetMethod("DecideMobility", ReflectionMembers),
                        prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(OfferTarget)));
                    for (int i = 0; i < 28; i++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (body.controlRight) right++;
                        if (!(bool)Get(nav, "TemporaryControl")) continue;
                        temporary++;
                        if (!(bool)Call(host, "TryPreparePathLine", run.Actor)) hidden++;
                        var record = Call(nav, "ReadTaskProgress", human.Bottom);
                        Require(Get(record, "Waiting").ToString() == "TemporaryControl" &&
                            Get(record, "Scope").ToString() == "None" && (bool)Get(nav, "HasBoundedFollowWait") &&
                            (long)Get(nav, "progressSequence") == progress,
                            "temporary strides cannot advance or fail the real Follow goal");
                    }
                    displaced = body.Center.X - origin;
                    var threat = new NPC();
                    threat.SetDefaults(NPCID.Harpy);
                    threat.active = true;
                    threat.position = new Vector2(body.Center.X + 12, floor * 16 - 40);
                    Main.npc[slot] = threat;
                    for (int i = 0; i < 10; i++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (body.controlJump) jumped++;
                        if ((bool)Get(nav, "TemporaryControl") && body.controlLeft) evaded++;
                    }
                    Console.WriteLine($"TEMP threat jumped={jumped} left={evaded} up={floor * 16 - body.Bottom.Y}");
                    Require(jumped > 4 && evaded > 0 && body.Bottom.Y < floor * 16 - 16 &&
                        (long)Get(nav, "progressSequence") == progress,
                        "an immediate contact threat overrides an offered position without advancing the Follow task");
                }
                finally
                {
                    Main.npc[slot] = original;
                    patch.UnpatchAll(patch.Id);
                    offeredTarget = null;
                }
                int resumed = 0;
                for (int tick = 0; tick < 190; tick++)
                {
                    run.StepToward(new Vector2(RoomX(42), floor * 16), new Vector2(2f, 0f));
                    if (body.controlLeft && !(bool)Get(nav, "TemporaryControl")) resumed++;
                }
                Console.WriteLine($"TEMP offered={temporary} right={right} hidden={hidden} displaced={displaced} left={resumed} final={body.Bottom} owner={human.Bottom}");
                Require(temporary > 20 && right > 20 && hidden == temporary && displaced > 20f && resumed > 30 &&
                    OnFloor(body, floor) && Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                    !(bool)Get(nav, "TemporaryControl"), "real action selection temporarily approaches the opening then returns to a moving owner");
            }
        }

        // A melee stand can stay reachable as a swing becomes available.
        // Supply the observed target and reachability only, never an attack.
        private static bool offeredReach;
        private static void OfferMelee(ref NPC __4, ref bool __5, ref bool __6, ref bool __9)
        {
            __4 = offeredTarget;
            __5 = true;
            __6 = offeredReach;
            __9 = true;
        }

        internal static void HoldTacticalStand(object host, object profiles, Player human)
        {
            const int floor = 80;
            using (var run = new Scenario(host, profiles, human, "stand-hold", RoomX(60), floor, () =>
            {
                Fill(30, 110, floor, TileID.Stone);
                for (int row = floor - 24; row < floor; row++) Fill(64, 64, row, TileID.Stone);
            }))
            {
                var nav = Navigator(run.Actor);
                var behavior = Get(run.Actor, "Behavior");
                var patch = new Harmony("JueMingR.Tests.Companions.OfferedStand");
                try
                {
                    patch.Patch(behavior.GetType().GetMethod("DecideMobility", ReflectionMembers),
                        prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(OfferMelee)));
                    int valid = ObserveStand(3, true);
                    int noOpening = ObserveStand(9, false);
                    int blocked = ObserveStand(96, false);
                    Console.WriteLine($"TEMP retained={valid} closed={noOpening} blocked={blocked} feet={run.Body.Bottom}");
                    Require(valid == 170 && noOpening >= 59 && noOpening < 85 && blocked >= 59 && blocked < 160 &&
                        run.Body.Bottom.X < 64 * 16, "an available melee stand remains valid while closed and unreachable alternatives expire");
                }
                finally { patch.UnpatchAll(patch.Id); offeredTarget = null; offeredReach = false; }

                int ObserveStand(int offset, bool reachable)
                {
                    offeredReach = reachable;
                    var body = run.Body;
                    offeredTarget = new NPC { active = true, width = 32, height = body.height };
                    var goal = body.Bottom + new Vector2(offset, 0);
                    offeredTarget.Center = body.Center + new Vector2(offset + (offeredTarget.width + body.width) / 2f, 0);
                    int retained = 0;
                    for (int i = 0; i < 170; i++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (GetOptional(nav, "tacticalGoal") is Vector2 offered && offered == goal)
                        {
                            if (offset < 10)
                                Require(OnFloor(body, floor) && Math.Abs(goal.X - body.Bottom.X) <= 10,
                                    "a close stand remains within walking tolerance for the observation");
                            retained++;
                        }
                        else if (retained > 0 || ((int)Get(behavior, "rejectedSites") & 1) != 0) break;
                    }
                    Console.WriteLine($"TEMP offset={offset} reach={reachable} retained={retained} rejected={Get(behavior, "rejectedSites")} body={body.Bottom} goal={goal}");
                    Require((((int)Get(behavior, "rejectedSites") & 1) != 0) == !reachable,
                        "the behavior host retires only a genuinely unavailable opening");
                    return retained;
                }
            }
        }

        private static void CheckUnknownRelease(Scenario run, Player human, Projectile hook)
        {
            var nav = Navigator(run.Actor);
            var body = run.Body;
            var mobility = Get(run.Actor, "Mobility");
            // Read the decision only. No native or network updates
            // run in the interval with simulated section state.
            int mode = Main.netMode;
            var sections = Main.sectionManager;
            try
            {
                Main.netMode = 1;
                Main.sectionManager = new WorldSections(2, 2);
                var missing = Call(Get(run.Actor, "Behavior"), "DecideMobility", body, human,
                    Get(run.Actor, "Preferences"), true, null, false, false, null, mobility, false, null);
                Console.WriteLine($"RESCUE missing={GetOptional(nav, "AwaitingCell")} action={Get(missing, "Activation")} active={hook.active} count={body.grapCount} release={body.releaseJump}");
                Require(Get(missing, "Activation").ToString() != "ReleaseHook" &&
                    GetOptional(nav, "AwaitingCell") is Point && hook.active && body.grapCount == 1 && body.releaseJump,
                    "a missing section blocks release and records the real dependency");
            }
            finally { Main.sectionManager = sections; Main.netMode = mode; }
        }

        internal enum RescueCase { Side, Wall, Alternate, Deferred, Unsafe, Recall }

        // Drop the support, not the actor. The real player update, emergency
        // choice, item outlet, hook flight and native jump own the entire fall.
        internal static void RescueFollow(object host, object profiles, Player human, RescueCase test)
        {
            const int upper = 60, lower = 108, wall = 58;
            using (var run = new Scenario(host, profiles, human, "hook-" + test, RoomX(60), upper, () =>
            {
                Fill(52, 77, upper, TileID.Stone);
                Fill(40, 111, lower, TileID.Stone);
                if (test == RescueCase.Wall)
                {
                    for (int row = 84; row < lower; row++) Fill(wall, wall, row, TileID.Stone);
                }
                else if (test == RescueCase.Alternate)
                {
                    // First equal-delay candidate is blocked by its own wall.
                    // The single right ledge accepts a real swept hook.
                    for (int row = 90; row < lower; row++) Fill(wall, wall, row, TileID.Stone);
                    Fill(62, 62, 93, TileID.Stone);
                }
                else Fill(wall, wall, 93, TileID.Stone);
            }))
            {
                var body = run.Body;
                var mobility = Get(run.Actor, "Mobility");
                var nav = Navigator(run.Actor);
                var hookItem = new Item(ItemID.GrapplingHook);
                var oldItem = body.miscEquips[4];
                bool oldFlag = Main.projHook[hookItem.shoot];
                int oldProjectile = Main.ProjectileUpdateLoopIndex;
                try
                {
                    Main.projHook[hookItem.shoot] = ContentSamples.ProjectilesByType[hookItem.shoot].aiStyle == 7;
                    body.miscEquips[4] = hookItem;
                    for (int i = 0; i < 145; i++) run.StepOwner(Vector2.Zero);
                    int life = body.statLife;
                    Require(!body.immune && !body.noFallDmg && !body.hasWings && !body.mount.Active &&
                        (float)Get(Get(mobility, "Observed"), "HookRange") > 0, "only the real equipped grapple protects this unshielded fall");
                    human.Bottom = new Vector2(RoomX(60), lower * 16);
                    for (int x = 52; x <= 77; x++) Main.tile[x, upper].active(false);
                    int shot = -1, attached = -1, hung = -1, released = -1, landed = -1;
                    int births = 0, key = 0, jumpPresses = 0, right = 0;
                    Projectile hook = null;
                    int probes = 0, settled = 0;
                    bool unsafeWell = test == RescueCase.Unsafe || test == RescueCase.Recall;
                    for (int i = 0; i < 500; i++)
                    {
                        if (unsafeWell && hung >= 0 && i == hung + 65)
                        {
                            Fill(40, 111, lower, TileID.Platforms);
                            if (test == RescueCase.Recall)
                            {
                                var id = ((CompanionProfile)Get(run.Actor, "Profile")).Id;
                                Require((bool)Call(host, "TryManualRecall", id) && !hook.active && body.Bottom == human.Bottom,
                                    "real recall at a safe owner removes a live attachment");
                            }
                            else body.releaseJump = false;
                        }
                        // At the first eligible shot, spend one native update
                        // releasing UseItem. Only the game can re-arm the input.
                        if (test == RescueCase.Deferred && i == 89) body.releaseUseItem = false;
                        run.StepToward(new Vector2(RoomX(83), lower * 16), new Vector2(hung < 0 ? 0 : 2, 0));
                        var current = (Projectile)GetOptional(mobility, "Hook");
                        if (test == RescueCase.Deferred && i == 89)
                            Require(current == null && body.releaseUseItem && Get(mobility, "Action").ToString() == "Hook" &&
                                Get(mobility, "Result").ToString() == "Deferred", "the real shot must first yield a native release frame");
                        if (current?.active == true && current.owner == body.whoAmI && current.type == hookItem.shoot &&
                            (hook == null || (int)current.key != key))
                        {
                            hook = current;
                            key = (int)hook.key;
                            births++;
                            if (shot < 0) shot = i;
                            Require(body.velocity.Y > 5 && body.Bottom.Y > (upper + 25) * 16,
                                "the real follower is falling fast from a lethal height before firing");
                        }
                        bool observed = (bool)Get(Get(mobility, "Observed"), "GrappleAttached");
                        if (observed && hung < 0)
                        {
                            hung = i;
                            Require(hook?.active == true && hook.ai[0] == 2 && (int)hook.key == key &&
                                hook.Center.X == RoomX(test == RescueCase.Alternate ? 62 : wall) &&
                                body.Bottom.Y < (lower - 8) * 16 && !Collision.SolidCollision(body.position + Vector2.UnitY, body.width, body.height) &&
                                Get(mobility, "Result").ToString() == "Completed", "a real unsupported wall attachment was observed");
                            if (unsafeWell)
                            {
                                for (int x = 40; x <= 111; x++) Main.tile[x, lower].active(false);
                                Fill(40, 111, 140, TileID.Stone);
                            }
                        }
                        if (unsafeWell && hung >= 0 && (i < hung + 65 || test == RescueCase.Unsafe && i == hung + 65))
                        {
                            if (GetOptional(nav, "lastReleaseProbe") is uint stamp && stamp == Main.GameUpdateCount) probes++;
                            Require(observed && hook.active && !body.controlJump && (bool)Get(nav, "HasBoundedFollowWait") &&
                                !(bool)Call(host, "TryPreparePathLine", run.Actor), "a hanging rescue waits without blind release, stale path or repeat shot");
                        }
                        if (NativeCompanionMobilityChecks.HookReleaseStartedThisUpdate(mobility) && body.controlJump) jumpPresses++;
                        if (hung >= 0 && released < 0 && !observed && hook != null && !hook.active &&
                            Get(mobility, "Action").ToString() == "ReleaseHook" && Get(mobility, "Result").ToString() == "Completed")
                            released = i;
                        if (test == RescueCase.Recall && hung >= 0 && i == hung + 65) released = i;
                        if (released >= 0 && landed < 0 && OnFloor(body, lower)) landed = i;
                        if (landed >= 0 && body.controlRight) right++;
                        if (hook?.active == true && (int)hook.key == key)
                        {
                            try { Main.ProjectileUpdateLoopIndex = hook.whoAmI; hook.Update(hook.whoAmI); }
                            finally { Main.ProjectileUpdateLoopIndex = oldProjectile; }
                            if (hook.active && hook.ai[0] == 2 && attached < 0) attached = i;
                            if (test == RescueCase.Side && i == hung)
                                CheckUnknownRelease(run, human, hook);
                        }
                        settled = landed >= 0 && OnFloor(body, lower) &&
                            Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .1f && human.Bottom.X == RoomX(83) ? settled + 1 : 0;
                        if (body.dead || settled >= 12) break;
                    }
                    Console.WriteLine($"RESCUE test={test} probes={probes} settled={settled} velocity={body.velocity} count={body.grapCount} shot={shot} attach={attached} observed={hung} released={released} landed={landed} births={births} jumps={jumpPresses} follow={right} life={life}/{body.statLife} feet={body.Bottom} owner={human.Bottom}");
                    if (test == RescueCase.Deferred) Require(shot == 90, "the still eligible rescue is retried on the next update");
                    if (unsafeWell)
                    {
                        // Recall ends the hang without ever accepting a release.
                        // Only the preview then exists. A successful release
                        // must transfer that buffer to playback without aliasing.
                        var motion = MotionProbe(nav);
                        var accepted = GetOptional(motion, "releasePath") as Array;
                        var preview = GetOptional(motion, "releasePreview") as Array;
                        bool separate = motion.GetType().GetField("releasePreview", ReflectionMembers) != null;
                        var used = separate && test == RescueCase.Recall ? preview : accepted;
                        Require(probes > 1 && probes <= 8 && used != null && used.Length <= 120 &&
                            (preview == null || preview.Length <= 120 && !ReferenceEquals(preview, accepted)) &&
                            (accepted == null || accepted.Length <= 120 && (!separate || test != RescueCase.Recall)),
                            "a long unsafe hang bounds both release buffers and never plays a rejected preview");
                    }
                    Require(shot > 0 && attached >= shot && hung > attached && births == 1, "a native falling follower fires and attaches one real hook");
                    Require(released > hung && landed >= released && jumpPresses == (test == RescueCase.Recall ? 0 : 1) && !hook.active && body.grapCount == 0 &&
                        settled >= 12 && body.statLife == life && !body.dead && right > 20 && OnFloor(body, lower) &&
                        Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing && Math.Abs(body.velocity.X) < .1f,
                        $"the same native hook detaches once, the body lands unharmed and resumes following its moving owner ({test})");
                }
                finally
                {
                    body.RemoveAllGrapplingHooks();
                    body.miscEquips[4] = oldItem;
                    Main.projHook[hookItem.shoot] = oldFlag;
                    Main.ProjectileUpdateLoopIndex = oldProjectile;
                }
            }
        }
    }
}
