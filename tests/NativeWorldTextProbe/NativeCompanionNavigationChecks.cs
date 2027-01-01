using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Events;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // One finite native leaf: value-query invariants plus actual Player.Update
    // takeoff/landing/next-direction consumption. No Steam/game/FPS claim.
    internal static class NativeCompanionNavigationChecks
    {
        private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
        private static Type navigation;
        private static Player basicRangedBody;
        private static bool UseBasicGeometry(Player player) => !ReferenceEquals(player, basicRangedBody);
        private static bool Query(string name,Player body,params object[] tail)
        { return (bool)navigation.GetMethod(name,Flags).Invoke(null,new object[]{body}.Concat(tail).ToArray()); }
        private static bool Support(Player body,bool platforms=true)
        { return Query("Supported",body,body.position,platforms); }
        private static bool ContactStep(Player body, int direction, out object result)
        {
            Type contact = navigation.GetNestedType("PlatformContact", BindingFlags.NonPublic);
            object policy = contact.GetMethod("Geometry", Flags).Invoke(null, new object[] { true });
            object[] args = { body, body.position, new Vector2(direction, body.gravity), policy, true, null, false };
            bool known = (bool)navigation.GetMethod("TryMove", Flags).Invoke(null, args);
            result = args[5];
            return known;
        }
        private static void TileAt(int x,int y,int type,int slope=0,bool half=false)
        { var tile=new Tile();tile.active(true);tile.type=(ushort)type;tile.slope((byte)slope);tile.halfBrick(half);Main.tile[x,y]=tile; }
        internal static void Run(object context, string focus = null)
        {
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player),"Spawn"),HarmonyPatchType.Prefix,"JueMingR.Tests.QuickItemOutlets");
            Main.spawnTileX=60;Main.spawnTileY=58;Main.leftWorld=Main.topWorld=0;Main.rightWorld=Main.maxTilesX*16;Main.bottomWorld=Main.maxTilesY*16;
            for(int x=2;x<118;x++)TileAt(x,60,TileID.Stone);
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host=Get(context,"Companions");var profiles=Get(host,"profiles");
            Require((bool)Get(host, "Enabled"), "companion native hooks: " + Get(host, "Feedback"));
            NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");Call(host,"Update",0UL);return (bool)Get(profiles,"Ready");});
            Require((bool)Call(host,"Create","斜平台原生代表"),"create native navigation profile");
            try { NativeQuickItemChecks.Until(()=>{Call(profiles,"Pump");return ((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Any(p=>p.Name=="斜平台原生代表");}); }
            catch (Exception failure) { throw new InvalidOperationException("navigation character save: " + Get(host, "Feedback"), failure); }
            Guid id=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Single(p=>p.Name=="斜平台原生代表").Id;
            Require((bool)Call(host,"Join",id),"join native navigation profile: "+Get(host,"Feedback"));
            var body=(Player)Call(host,"GetBody",id);var actor=Call(host,"Owned",body);var human=Main.LocalPlayer;
            navigation=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionNativeContact",true);
            var oldTiles=Main.tile;int oldX=Main.maxTilesX,oldY=Main.maxTilesY;double surface=Main.worldSurface;float bottom=Main.bottomWorld,right=Main.rightWorld;
            var humanPosition=human.position;var originalPosition=body.position;var originalVelocity=body.velocity;
            var scratch=typeof(Collision).GetFields(Flags).Where(f=>new[]{"up","down","stair","stairFall","sloping","honey","shimmer","landMine"}.Contains(f.Name)).ToArray();
            var scratchValues=scratch.Select(f=>f.GetValue(null)).ToArray();
            try
            {
                Require(Main.netMode==0,"native navigation leaf uses isolated single-player physics");
                Main.maxTilesX=160;Main.maxTilesY=160;Main.tile=new Tile[160,160];
                for(int x=0;x<160;x++)for(int y=0;y<160;y++)Main.tile[x,y]=new Tile();
                Main.worldSurface=40;Main.bottomWorld=160*16;Main.rightWorld=160*16;
                if (focus == "planned")
                {
                    NativeCompanionPlannedMovementChecks.Run(host, actor, body, human);
                    return;
                }
                if (focus == "doors")
                {
                    NativeCompanionDoorFollowChecks.Run(host, actor, body, human);
                    return;
                }
                if (focus == "tail" || focus == "hooks" || focus == "wired")
                {
                    NativeCompanionFacilityFollowChecks.Run(host, actor, body, human, focus);
                    return;
                }
                if (focus == "dynamic")
                {
                    DynamicNavigation(host, actor, body, human);
                    return;
                }
                CommonMotionSample(host, body, human);
                var probe=new Player{width=20,height=42,active=true,position=new Vector2(1608,1118),gravity=.4f,gravDir=1,maxRunSpeed=3,runAcceleration=.08f,runSlowdown=.2f,maxFallSpeed=10};
                TileAt(100,72,TileID.Platforms,1);
                var references=new List<Tuple<int,int,Tile>>();for(int x=94;x<108;x++)for(int y=66;y<77;y++)references.Add(Tuple.Create(x,y,Main.tile[x,y]));
                for(int i=0;i<scratch.Length;i++)scratch[i].SetValue(null,i%2==0);
                var beforeScratch=scratch.Select(f=>f.GetValue(null)).ToArray();var beforePosition=probe.position;var beforeVelocity=probe.velocity;
                Require(Support(probe) && !Support(probe,false),"one-pixel advanced contact detects slope1 platform; fall-through excludes same platform");
                Require(ContactStep(probe, -1, out _), "continuous ascending platform steps retain corrected Y");
                Require(probe.position==beforePosition && probe.velocity==beforeVelocity,"support and continuous walking queries never move the actual body");
                Main.tile[100,72]=new Tile();TileAt(100,72,TileID.Platforms,2);probe.position=new Vector2(1592,1114);
                Require(Support(probe) && !Support(probe,false),"mirror platform support uses same native geometry");
                TileAt(100,72,TileID.Platforms);probe.position=new Vector2(1600,1110);Require(Support(probe),"ordinary platform support is preserved");
                TileAt(100,72,TileID.Stone,0,true);probe.position=new Vector2(1600,1118);Require(Support(probe),"half-brick support is preserved");
                Require(scratch.Select(f=>f.GetValue(null)).SequenceEqual(beforeScratch),"all eight native scratch flags restored across every query");
                foreach(var entry in references.Where(t=>t.Item1!=100 || t.Item2!=72))Require(ReferenceEquals(Main.tile[entry.Item1,entry.Item2],entry.Item3),"query preserved loaded tile instance");
                Main.tile[98,70]=null;
                Require(!Support(probe) && Main.tile[98,70]==null && !ContactStep(probe, 1, out _),
                    "null native footprint remains distinct unknown and is never allocated by prediction");
                var brain=Activator.CreateInstance(host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionBehaviorHost"),true);
                var unknownOwner=new Player{active=true,position=probe.position+new Vector2(100,0)};
                var intent = NativeCompanionBehaviorChecks.DecideObserved(brain, probe, unknownOwner, new CompanionBehavior(), true);
                Require((int)Get(intent,"Move")==0 && !(bool)Get(intent,"Jump") && !(bool)Get(intent,"Drop"),
                    "unknown body geometry cannot be mistaken for an airborne horizontal route grant");
                Main.tile[98,70]=new Tile();
                for(int x=80;x<125;x++)TileAt(x,72,TileID.Stone);
                TileAt(101,71,TileID.Stone);probe.position=new Vector2(1592,1110);
                Require(ContactStep(probe, 1, out object nativeStep) && !(bool)Get(nativeStep, "Wall"),
                    "one normal native step remains walkable without a false tall-wall decision");
                Main.tile[101,71]=new Tile();
                for (int x = 80; x < 125; x++) Main.tile[x, 72] = new Tile();
                TileAt(100,72,TileID.Platforms,1);
                for(int x=80;x<125;x++)TileAt(x,73,TileID.Stone);
                NativeLanding(host,actor,body,human);
                NativeWallCrossing(host,actor,body,human);
                NativeDetour(host,actor,body,human);
                NativeCompanionMobilityChecks.Run(host,body,human);
                NativeAttackChoice(host,actor,body,human);
                NativeAirEscape(host,actor,body,human,id);
                NativePetAndEventItems(host,body);
                // Keep the real arrows and thrown items from the shape checks
                // out of the preceding native combat simulation.
                NativeCompanionPlannedMovementChecks.Run(host, actor, body, human);
                NativeCompanionShapeHandChecks.Run(host, actor, body, human);
                Require(human.active && !human.dead, "normal follow scenarios start with a live owner before the legacy lethal protection test");
                NativeCompanionDoorFollowChecks.Run(host, actor, body, human);
                NativeCompanionFacilityFollowChecks.Run(host, actor, body, human);
                // The facility fixtures finish at the native outcome and can
                // leave the shared test actor in a genuine death/cooldown
                // lifecycle. Use a fresh saved actor for continuous follow.
                Call(host, "Recall", id);
                Guid retired = id;
                NativeQuickItemChecks.Until(() => { Call(host,"Update",0UL); return !((IDictionary)Get(host,"actors")).Contains(retired); });
                Require((bool)Call(host, "Create", "持续跟随原生代表"), "create independent dynamic navigation profile at the normal entry");
                id = (Guid)Get(host, "LastCreatedId");
                NativeQuickItemChecks.Until(() => { Call(profiles,"Pump"); return (bool)Call(profiles,"IsSaved",id); });
                Require((bool)Call(host,"Join",id), "join independently persisted dynamic profile: " + Get(host,"Feedback"));
                body = (Player)Call(host,"GetBody",id);
                actor = Call(host,"Owned",body);
                Require(body.active && !body.dead, "the new real body is alive before measuring dynamic inputs");
                DynamicNavigation(host, actor, body, human);
                Console.WriteLine("PASS companion navigation: native slope/halfbrick/platform contact, continuous uphill, cliff/drop, scratch/tile identity, bounded dependency cache and actual update landing-direction retirement. No historical exact terrain/Steam/FPS claim.");
            }
            finally
            {
                Main.tile=oldTiles;Main.maxTilesX=oldX;Main.maxTilesY=oldY;Main.worldSurface=surface;Main.bottomWorld=bottom;Main.rightWorld=right;
                body.position=originalPosition;body.velocity=originalVelocity;human.position=humanPosition;
                for(int i=0;i<scratch.Length;i++)scratch[i].SetValue(null,scratchValues[i]);Call(host,"Recall",id);
            }
        }

        private static void CommonMotionSample(object host, Player body, Player human)
        {
            for (int x = 61; x < 110; x++) TileAt(x, 82, TileID.Stone);
            body.position = new Vector2(72 * 16, 82 * 16 - body.height);
            body.velocity = Vector2.Zero;
            human.position = body.position;
            for (int i = 0; i < 18; i++) NativeStep(host, body);
            long idle = 0, idleMaximum = 0;
            for (int i = 0; i < 120; i++)
            {
                long step = TimedNativeStep(host, body);
                idle += step; idleMaximum = Math.Max(idleMaximum, step);
            }

            human.position += new Vector2(500, 0);
            int firstMove = -1, walking = 0, lost = 0;
            long moving = 0, movingMaximum = 0;
            for (int i = 0; i < 65; i++)
            {
                long step = TimedNativeStep(host, body);
                moving += step; movingMaximum = Math.Max(movingMaximum, step);
                if (body.controlRight) { if (firstMove < 0) firstMove = i; walking++; }
                else if (firstMove >= 0) lost++;
            }

            int wall = (int)(body.Right.X + 8) / 16 + 1;
            for (int y = 71; y < 82; y++) TileAt(wall, y, TileID.Stone);
            int braking = -1;
            for (int i = 0; i < 12; i++)
            {
                NativeStep(host, body);
                if (!body.controlRight) { braking = i; break; }
            }
            for (int y = 71; y < 82; y++) Main.tile[wall, y] = new Tile();
            int recovering = -1;
            for (int i = 0; i < 12; i++)
            {
                NativeStep(host, body);
                if (body.controlRight) { recovering = i; break; }
            }
            Console.WriteLine(FormattableString.Invariant($"NAV_COMMON idle120Ms={Milliseconds(idle):F2} idleMaxMs={Milliseconds(idleMaximum):F2} moving65Ms={Milliseconds(moving):F2} movingMaxMs={Milliseconds(movingMaximum):F2} firstControl={firstMove} held={walking} releasedDuringOrdinaryMotion={lost} brakeUpdate={braking} recoveryUpdate={recovering}"));
            Require(firstMove >= 0 && walking > 0 && braking >= 0 && recovering >= 0, "real route responds to moving owner, wall and restored terrain");
        }

        private static void NativeDetour(object host, object actor, Player body, Player human)
        {
            // Player.Update applies the space multiplier around rows 47–62.
            // Keep that real shortcut control, then repeat the same geometry
            // in ordinary gravity, where the west stair is required.
            NativeDetour(host, actor, body, human, 0);
            NativeDetour(host, actor, body, human, 32);
        }

        private static void NativeDetour(object host, object actor, Player body, Player human, int shift)
        {
            var area = new Dictionary<Point, Tile>();
            var profile = (CompanionProfile)Get(actor, "Profile");
            var originalPotion = body.inventory[44];
            var originalOwnerVelocity = human.velocity;
            const int origin = 43; // Beyond Player.BordersMovement's 40-tile inset.
            for (int x = 14 + origin; x <= 55 + origin; x++)
                for (int y = 35 + shift; y <= 66 + shift; y++)
                { area[new Point(x, y)] = Main.tile[x, y]; Main.tile[x, y] = new Tile(); }
            try
            {
                for (int x = 14 + origin; x <= 55 + origin; x++) TileAt(x, 62 + shift, TileID.Stone);
                for (int x = 34 + origin; x <= 53 + origin; x++)
                    for (int y = 47 + shift; y < 62 + shift; y++) TileAt(x, y, TileID.Stone);
                for (int x = 18 + origin; x <= 22 + origin; x++) TileAt(x, 58 + shift, TileID.Platforms);
                for (int x = 20 + origin; x <= 25 + origin; x++) TileAt(x, 54 + shift, TileID.Platforms);
                for (int x = 24 + origin; x <= 29 + origin; x++) TileAt(x, 50 + shift, TileID.Platforms);
                for (int x = 27 + origin; x <= 34 + origin; x++) TileAt(x, 47 + shift, TileID.Platforms);
                body.position = new Vector2((30 + origin) * 16, (62 + shift) * 16 - body.height);
                body.velocity = Vector2.Zero;
                body.jump = 0;
                body.releaseJump = true;
                body.ResetFallDamage();
                Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
                human.position = new Vector2((39 + origin) * 16, (47 + shift) * 16 - human.height);
                var auto = NativeCompanionAutoTeleportChecks.Preferences();
                auto.AutoTeleportBlockedSeconds = 2;
                Require((bool)Call(host, "SetBehavior", profile.Id, auto), "enable the blocked-only policy for the actual backtrack");
                body.inventory[44] = new Item(ItemID.WormholePotion);
                int initialAdmissions = (int)(GetOptional(host, "AutoTeleportAdmissions") ?? 0);
                var initial = body.position;
                long elapsed = 0, maximum = 0;
                int ticks = 0, firstAway = -1, largestSlice = 0;
                float weakest = float.MaxValue;
                object movement = Get(Get(actor, "Behavior"), "Navigator");
                int work = 0, previousWork = 0;
                for (; ticks < 1200 && Vector2.DistanceSquared(body.Center, human.Center) > 55 * 55; ticks++)
                {
                    human.velocity.X = ticks % 80 < 40 ? .35f : -.35f;
                    human.position.X += human.velocity.X;
                    long step = TimedNativeStep(host, body);
                    elapsed += step; maximum = Math.Max(maximum, step);
                    weakest = Math.Min(weakest, body.gravity);
                    int nextWork = previousWork + NativeCompanionVerticalFollowChecks.CapturedCells(actor);
                    largestSlice = Math.Max(largestSlice, nextWork - previousWork);
                    previousWork = nextWork;
                    if (firstAway < 0 && body.position.X < initial.X - 12) firstAway = ticks;
                    if (ticks % 90 == 0 || ticks >= 104 && ticks <= 130)
                        Console.WriteLine($"NAV DETOUR phase={ticks} body={body.Bottom}/{body.velocity} {NativeCompanionVerticalFollowChecks.PlanStatus(movement)} " +
                            $"query={Get(movement,"QueryStatus")}/{Get(movement,"revision")} status={Get(actor,"Status")} " +
                            $"{NativeCompanionVerticalFollowChecks.RefinementTrace(movement)} {NativeCompanionVerticalFollowChecks.RouteTrace(movement)}");
                }
                Console.WriteLine("NAV_ROUTE offset=" + shift + " gravity=" + weakest + " detourTicks=" + ticks + " firstAway=" + firstAway + " totalWork=" + (previousWork - work) +
                    " maxSlice=" + largestSlice + FormattableString.Invariant($" nativeStepMs={Milliseconds(elapsed):F2} nativeMaxMs={Milliseconds(maximum):F2}") +
                    " actual=" + body.position + " goal=" + human.position + " status=" + Get(actor, "Status"));
                Require(ticks < 1200 && !(bool)Get(actor, "Faulted") &&
                    (shift == 0 ? weakest < .2f : weakest >= .39f && firstAway >= 0),
                    "the upper owner is reached in space and the ordinary-gravity body must first backtrack to the stairs");
                Require(body.inventory[44].type == ItemID.WormholePotion && body.inventory[44].stack == 1 &&
                    (int)(GetOptional(host, "AutoTeleportAdmissions") ?? 0) == initialAdmissions,
                    "native backtracking, jumping and platform traversal toward a moving owner never need a paid fallback");
                Require(largestSlice <= 96 * 64 && previousWork > work, "detour consumes bounded snapshots inside its selected world-step limit");
            }
            finally
            {
                foreach (var cell in area) Main.tile[cell.Key.X, cell.Key.Y] = cell.Value;
                body.inventory[44] = originalPotion;
                human.velocity = originalOwnerVelocity;
                Call(host, "SetBehavior", profile.Id, profile.Behavior);
            }
        }

        // This group already requires a fresh actor after facility use. A
        // diagnostic may run it directly when the earlier group fails.
        private static void DynamicNavigation(object host, object actor, Player body, Player human)
        {
            // This fixture restores equipment, tile map and profile in its
            // finally. Keep the original verdict while checking the independent
            // combat and enclosed-room behavior after it.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo movementFailure = null;
            try { NativeCompanionDynamicFollowChecks.Run(host, actor, body, human, comparison: false); }
            catch (Exception error) when (NativeCompanionVerticalFollowChecks.CaseFailure(error))
            {
                Console.WriteLine("NAV DYNAMIC FAILED: " + error);
                movementFailure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
            }
            NativeMovingCombat(host, actor, body, human);
            NativeClosedRoom(host, actor, body, human);
            NativePaladinShare(host, body, human);
            movementFailure?.Throw();
        }

        private static void NativeMovingCombat(object host, object actor, Player body, Player human)
        {
            var profile = (CompanionProfile)Get(actor, "Profile");
            var area = new Dictionary<Point, Tile>();
            var originalPosition = body.position;
            var originalOwner = human.position;
            var originalVelocity = body.velocity;
            var oldTarget = Main.npc[17];
            var oldWeapon = body.inventory[41];
            var oldAmmo = body.inventory[54];
            var prior = new HashSet<int>(Main.projectile.Where(p => p.active).Select(p => (int)p.key));
            try
            {
                for (int x = 52; x <= 111; x++)
                    for (int y = 76; y <= 91; y++)
                    { area[new Point(x, y)] = Main.tile[x, y]; Main.tile[x, y] = new Tile(); }
                for (int x = 52; x <= 111; x++) TileAt(x, 86, TileID.Stone);
                body.position = new Vector2(64 * 16, 86 * 16 - body.height);
                body.velocity = Vector2.Zero;
                body.ResetFallDamage();
                human.position = body.position;
                body.inventory[41] = new Item(ItemID.VenusMagnum);
                body.inventory[54] = new Item(ItemID.MusketBall) { stack = 40 };
                body.selectedItemState.Select(41);
                object navigationPlan = Get(Get(actor, "Behavior"), "Navigator");
                Call(navigationPlan, "ResetPosition");
                Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior { Follow = true, AttackEnabled = true,
                    MainWeapons = new[] { new CompanionWeaponPreference(ItemID.VenusMagnum, 0, 41) } }), "use the real configured follow-and-attack preference");
                var target = new NPC();
                InitializeTarget(target, 17, body.Center + new Vector2(225, -4));
                target.life = target.lifeMax = 100000;
                target.damage = 0;
                Main.npc[17] = target;
                int movingUse = 0, paidOnMove = 0, move = 0;
                human.position += new Vector2(120, 0);
                for (int t = 0; t < 85; t++)
                {
                    human.position += new Vector2(1.75f, 0);
                    var before = body.position;
                    int ammo = body.inventory[54].stack;
                    NativeCombatStep(host, body);
                    if (body.position.X - before.X < .4f) continue;
                    move++;
                    if (body.controlUseItem) movingUse++;
                    if (body.inventory[54].stack < ammo) paidOnMove++;
                }
                Console.WriteLine($"FOLLOW MOVING COMBAT motion={move} heldDuringMotion={movingUse} paidOnMove={paidOnMove} ammo={body.inventory[54].stack}/40 targetLife={target.life}");
                Require(move > 40 && movingUse > 15 && paidOnMove > 0 && target.life < target.lifeMax,
                    "normal Follow and aims both remain in the final input, with real motion, ammunition consumption and an enemy hit");
                Require(((CompanionProfile)Get(actor, "Profile")).Behavior.MainWeapons.Single().Type == ItemID.VenusMagnum,
                    "the prior flight and current ordinary attack keep the configured weapon preference");
            }
            finally
            {
                foreach (var p in Main.projectile)
                    if (p.active && p.owner == body.whoAmI && !prior.Contains((int)p.key)) p.Kill();
                foreach (var cell in area) Main.tile[cell.Key.X, cell.Key.Y] = cell.Value;
                Main.npc[17] = oldTarget;
                body.inventory[41] = oldWeapon; body.inventory[54] = oldAmmo;
                body.position = originalPosition; body.velocity = originalVelocity; human.position = originalOwner;
                Call(host, "SetBehavior", profile.Id, profile.Behavior);
                Call(Get(Get(actor, "Behavior"), "Navigator"), "ResetPosition");
            }
        }

        private static void NativeClosedRoom(object host, object actor, Player body, Player human)
        {
            var area = new Dictionary<Point,Tile>();
            var profile = (CompanionProfile)Get(actor, "Profile");
            var behavior = Get(actor, "Behavior");
            object navigationPlan = Get(behavior, "Navigator");
            var oldArmor = (Item[])body.armor.Clone();
            var start = body.position;
            var ownerStart = human.position;
            var velocity = body.velocity;
            try
            {
                for(int x=49;x<=101;x++) for(int y=77;y<=92;y++)
                { area[new Point(x,y)]=Main.tile[x,y]; Main.tile[x,y]=new Tile(); }
                for(int x=49;x<=101;x++) TileAt(x,89,TileID.Stone);
                for(int x=58;x<=65;x++) TileAt(x,83,TileID.Stone);
                for(int y=84;y<89;y++) { TileAt(58,y,TileID.Stone); TileAt(65,y,TileID.Stone); }
                for(int i=0;i<body.armor.Length;i++) body.armor[i]=new Item();
                body.position=new Vector2(61*16,89*16-body.height); human.position=body.position;
                body.velocity=Vector2.Zero;
                body.ResetFallDamage();
                Call(host,"SetBehavior",profile.Id,new CompanionBehavior{Follow=true,AttackEnabled=false});
                Call(navigationPlan,"ResetPosition");
                for(int i=0;i<5;i++) NativeStep(host,body);
                human.position=new Vector2(80*16,89*16-human.height);
                for(int i=0;i<280;i++) NativeStep(host,body);
                string enclosed = Get(navigationPlan, "QueryStatus").ToString();
                int starts = (int)Get(navigationPlan, "revision"), newWork = 0;
                for (int i = 0; i < 240; i++) { NativeStep(host, body); newWork += NativeCompanionVerticalFollowChecks.CapturedCells(actor); }
                int newStarts = (int)Get(navigationPlan, "revision") - starts;
                int replacementWork = 0;
                Require(body.Right.X <= 65 * 16 && !body.dead && newStarts <= 8,
                    "an enclosed real body remains safe and does not continually restart its search");
                var mobility = Get(actor,"Mobility");
                float oldJump = (float)Get(Get(mobility,"Observed"),"JumpSpeed");
                body.armor[3] = new Item(ItemID.FrogLeg);
                for(int i=0;i<75;i++) { NativeStep(host,body); replacementWork += NativeCompanionVerticalFollowChecks.CapturedCells(actor); }
                float strongerJump = (float)Get(Get(mobility,"Observed"),"JumpSpeed");
                bool rechecked = replacementWork > 0;
                Console.WriteLine($"FOLLOW CLOSED ROOM enclosed={enclosed} waitingStarts={newStarts} waitingWork={newWork} " +
                    $"newJump={oldJump:F2}/{strongerJump:F2} newWork={replacementWork} body={body.position}");
                Require(strongerJump > oldJump && rechecked && body.position.X < 65*16,
                    "an actual native jump equipment improvement wakes the settled closed proof with unchanged room and goal");
                for(int y=84;y<89;y++) Main.tile[65,y]=new Tile();
                int response=-1;
                for(int i=0;i<150;i++) { NativeStep(host,body); if(response<0 && body.controlRight) response=i; }
                Console.WriteLine($"FOLLOW CLOSED ROOM enclosed={enclosed} waitingStarts={newStarts} waitingWork={newWork} newJump={oldJump:F2}/{strongerJump:F2} newWork={replacementWork} openedResponse={response} body={body.position}");
                Require(response>=0 && response<10 && body.position.X>66*16,"opening the real relevant obstruction wakes actual follow and the actor leaves its room");
            }
            finally
            {
                foreach(var cell in area) Main.tile[cell.Key.X,cell.Key.Y]=cell.Value;
                Array.Copy(oldArmor,body.armor,oldArmor.Length);
                body.position=start; body.velocity=velocity; human.position=ownerStart;
                Call(host,"SetBehavior",profile.Id,profile.Behavior);
                Call(navigationPlan,"ResetPosition");
            }
        }

        private static void NativeWallCrossing(object host,object actor,Player body,Player human)
        {
            for(int y=71;y<73;y++)TileAt(106,y,TileID.Stone);
            try
            {
                body.position=new Vector2(106*16-body.width-1,73*16-body.height);
                body.velocity=Vector2.Zero;body.releaseJump=false;
                human.position=body.position+new Vector2(130,0);
                NativeStep(host,body);
                Require(!body.controlJump && body.releaseJump,"real obstacle demand allows the initializing jump release");
                object navigation = Get(Get(actor, "Behavior"), "Navigator");
                int takeoff=-1, cleared=-1;
                for(int tick=0;tick<120 && body.position.X<107*16;tick++)
                {
                    NativeStep(host,body);
                    if(takeoff<0 && body.controlJump && body.velocity.Y<0 && body.Bottom.Y<73*16-4)takeoff=tick;
                    if(body.position.X>=107*16)cleared=tick;
                    if (tick <= 25 || tick % 10 == 0 || tick == takeoff || tick == cleared)
                        Console.WriteLine($"NAV WALL TRACE tick={tick} body={body.Bottom}/{body.velocity} " +
                            $"keys={body.controlLeft}/{body.controlRight}/{body.controlJump} released={body.releaseJump} " +
                            $"support={Get(navigation, "Supported")} goal={Get(navigation, "lastGoal")} " +
                            $"{NativeCompanionVerticalFollowChecks.RefinementTrace(navigation)} {NativeCompanionVerticalFollowChecks.RouteTrace(navigation)}");
                }
                Console.WriteLine($"NAV WALL takeoff={takeoff} cleared={cleared} body={body.position}/{body.velocity}");
                Require(takeoff>=0 && cleared>takeoff && !(bool)Get(actor,"Faulted"),
                    "a legal native vertical ascent can clip the initial wall face and still physically clear its far side: "+body.position+" "+body.velocity+" "+Get(actor,"Status"));
            }
            finally { for(int y=71;y<73;y++)Main.tile[106,y]=new Tile(); }
        }
        private static void NativeLanding(object host,object actor,Player body,Player human)
        {
            body.position=new Vector2(1608,72*16+8-body.height);body.velocity=Vector2.Zero;human.position=body.position;
            for(int tick=0;tick<8;tick++)NativeStep(host,body);
            Require(!(bool)Get(actor,"Faulted") && Support(body),"real native update settles on slope platform: "+body.position+" "+body.velocity+" "+Get(actor,"Status"));
            for (int x = 95; x <= 102; x++) TileAt(x, 67, TileID.Platforms);
            var start=body.position;
            human.position=new Vector2(body.position.X, 67*16-human.height);
            bool airborne=false,landed=false;
            // Model first-activation input without the old fixture's manual
            // releaseJump=true. The destination remains above throughout.
            body.releaseJump=false;
            NativeStep(host,body);
            Require(!body.controlJump && body.releaseJump,"native JumpMovement really consumes a neutral frame at first takeoff");
            for(int tick=0;tick<150;tick++)
            {
                NativeStep(host,body);
                Require(!(bool)Get(actor,"Faulted"),"actual native navigation must not hide update exception: "+Get(actor,"Status"));
                airborne|=body.position.Y<start.Y-2 && body.velocity.Y<0;
                if(airborne && body.velocity.Y>=0 && Support(body) && Math.Abs(body.Bottom.Y - 67 * 16) <= 2)
                { landed=true; break; }
            }
            Require(airborne && landed,"actual follow input takes off and lands on slope platform");
            // Set only the fixture's incoming pose. A millimetre of geometric
            // support while falling does not supply native takeoff admission.
            for (int x = 93; x <= 103; x++) TileAt(x, 63, TileID.Platforms);
            human.position=new Vector2(body.position.X, 63*16-human.height);
            body.position-=new Vector2(0,.5f);body.velocity=new Vector2(0,.5f);body.releaseJump=false;
            start=body.position;
            NativeStep(host,body);
            Require(!body.controlJump && body.releaseJump,"native update consumes release from a pre-landing support pose");
            airborne=landed=false;
            var movementState = Get(Get(actor, "Behavior"), "Navigator");
            for(int tick=0;tick<150;tick++)
            {
                NativeStep(host,body);
                airborne|=body.position.Y<start.Y-2 && body.velocity.Y<0;
                if (tick % 20 == 0)
                    Console.WriteLine($"NAV LANDING second tick={tick} feet={body.Bottom}/{body.velocity} target={human.Bottom} " +
                        $"jump={body.controlJump}/{body.releaseJump} {NativeCompanionVerticalFollowChecks.PlanStatus(movementState)}");
                if(airborne && body.velocity.Y>=0 && Support(body) && Math.Abs(body.Bottom.Y - 63 * 16) <= 2)
                { landed=true; break; }
            }
            Require(airborne && landed,"continuously elevated goal permits a second real takeoff and landing after pre-landing release");
            Vector2 landedPose = body.position, landedVelocity = body.velocity;
            bool carriedStairs = body.stairFall;
            human.position=body.position-new Vector2(100,0);
            NativeStep(host,body);
            if (!body.controlLeft || body.controlRight)
            {
                var movement = Get(Get(actor,"Behavior"),"Navigator");
                Console.WriteLine($"NAV LANDING landed={landedPose}/{landedVelocity} oldStair={carriedStairs} after={body.position}/{body.velocity} stair={body.stairFall} owner={human.position} expectedLeft={body.controlLeft}/{body.controlRight} {NativeCompanionVerticalFollowChecks.PlanStatus(movement)} status={Get(actor,"Status")}");
            }
            Require(body.controlLeft && !body.controlRight && !(bool)Get(actor,"Faulted"),"after genuine slope landing old jump direction retires and new owner direction enters Player.Update");
            var at=body.position;body.Update(body.whoAmI);Require(body.position==at,"same world-step duplicate native body update remains suppressed");
            for (int x = 93; x <= 103; x++) { Main.tile[x, 63] = new Tile(); Main.tile[x, 67] = new Tile(); }
        }

        private static void NativeAttackChoice(object host,object actor,Player body,Player human)
        {
            var id=((CompanionProfile)Get(actor,"Profile")).Id;
            var items=(Item[])body.inventory.Clone();
            var wallTarget=Main.npc[7];var openTarget=Main.npc[8];
            var itemRules=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemRules",true);
            Func<int,bool> eligible=type=>(bool)itemRules.GetMethod("WeaponEligible",Flags).Invoke(null,new object[]{new Item(type)});
            Require(eligible(ItemID.CoinGun) && eligible(5519) && eligible(ItemID.BlandWhip) && !eligible(ItemID.WoodenArrow) && !eligible(ItemID.CopperPickaxe),
                "main-weapon preferences distinguish coin-ammo weapon, projectile axe and whip from ammunition and tools");
            CheckAutomaticTools(host,body,itemRules);
            try
            {
                for(int x=80;x<148;x++)TileAt(x,73,TileID.Stone);
                for(int y=62;y<73;y++)TileAt(104,y,TileID.Stone);
                body.position=new Vector2(110*16,73*16-body.height);body.velocity=Vector2.Zero;
                human.position=body.position-new Vector2(246,0);
                body.inventory[40]=new Item(ItemID.WoodenSword);
                body.inventory[41]=new Item(ItemID.WoodenBow);
                body.inventory[42]=new Item(ItemID.Shuriken){stack=30};
                body.inventory[54]=new Item(ItemID.WoodenArrow){stack=40};
                InitializeTarget(wallTarget,7,body.Center+new Vector2(-155,-8));
                InitializeTarget(openTarget,8,body.Center+new Vector2(265,-8));
                // Zero preferred weapons naturally find a funded bow and a
                // visible farther actor-centered target. Prove a real hit.
                var zero=new CompanionBehavior{Follow=false,HealthRecoveryEnabled=false};
                body.inventory[42]=new Item();
                Call(host,"SetBehavior",id,zero);
                for(int tick=0;tick<100 && openTarget.life==openTarget.lifeMax;tick++)NativeCombatStep(host,body);
                Require(!(bool)Get(actor,"Faulted") && openTarget.life<openTarget.lifeMax && wallTarget.life==wallTarget.lifeMax && body.inventory[54].stack<40,
                    "wall behind closer enemy falls back to a real native bow hit on the farther reachable enemy: "+Get(actor,"Status")+" selected="+body.selectedItem+" aim="+Get(actor,"Aim"));
                var preferred=zero.Clone();
                preferred.MainWeapons=new[]{new CompanionWeaponPreference(ItemID.WoodenSword,0,40),new CompanionWeaponPreference(ItemID.WoodenBow,0,41)};
                Call(host,"SetBehavior",id,preferred);
                body.inventory[42]=new Item(ItemID.Shuriken){stack=30};
                body.inventory[54]=new Item();
                for(int tick=0;tick<100 && body.inventory[42].stack==30;tick++)NativeCombatStep(host,body);
                Require(body.selectedItem==42 && body.inventory[42].stack<30,
                    "unfunded bow and out-of-range other preference permit actual use of a third own-bag weapon");
                Require(((CompanionProfile)Get(actor,"Profile")).Behavior.MainWeapons.Length==2,"fallback never becomes a new preference");
                body.inventory[54]=new Item(ItemID.WoodenArrow){stack=40};
                for(int tick=0;tick<100 && body.inventory[54].stack==40;tick++)NativeCombatStep(host,body);
                Require(body.selectedItem==41 && body.inventory[54].stack<40,"replenished bow again starts a native attack at its preferred range");
                var combat=Get(actor,"Combat");
                bool hasDebugWork = GetOptional(combat, "CandidateSweeps") != null;
                int sweeps = hasDebugWork ? (int)Get(combat,"CandidateSweeps") : 0;
                int probes = hasDebugWork ? (int)Get(combat,"PairProbes") : 0;
                int shots = hasDebugWork ? (int)Get(combat,"BasicShotReplays") : 0;
                for(int tick=0;tick<12;tick++)
                { NativeCombatStep(host,body);Require(body.selectedItem==41,"small unchanged distance keeps the same selected weapon"); }
                if (hasDebugWork)
                {
                    int newSweeps=(int)Get(combat,"CandidateSweeps")-sweeps,newProbes=(int)Get(combat,"PairProbes")-probes;
                    Require(newSweeps>0 && newSweeps<=12 && newProbes<=newSweeps,"native attack workload admits at most one sweep and one pair probe per world step");
                    int newShots=(int)Get(combat,"BasicShotReplays")-shots;
                    Require(newShots>0 && newShots<=12*4,"stable open and blocked native targets reuse bounded basic shot checks before the actual item consumer");
                }
                wallTarget.active=false;
                openTarget.Center = body.Center + new Vector2(46, -4);
                foreach (var shot in Main.projectile) if (shot.active && shot.owner == body.whoAmI) shot.active = false;
                Array.Clear(openTarget.immune, 0, openTarget.immune.Length);
                int bowStack = body.inventory[54].stack, beforeClose = openTarget.life;
                for (int tick = 0; tick < 80 && openTarget.life == beforeClose; tick++)
                {
                    NativeCombatStep(host, body);
                    Require(body.selectedItem != 40 || body.itemAnimation == 0, "native frame discovery does not start an out-of-shape swing");
                }
                Require(body.inventory[54].stack < bowStack && openTarget.life < beforeClose,
                    "46px remains in the old coarse range but only the original bow reaches this target");
                // The headless native item frame is 24px. Its late rectangle
                // reaches this forward offset. The former 46px case only
                // entered the old coarse radius and could swing at air.
                openTarget.Center=body.Center+new Vector2(28,-4);
                bool swordSelected = false;
                for(int tick=0;tick<100 && (body.selectedItem!=40 || body.itemAnimation<=0);tick++)
                { NativeCombatStep(host,body); swordSelected |= body.selectedItem == 40; }
                if (body.selectedItem != 40 || body.itemAnimation <= 0)
                {
                    var swing = Get(Get(actor, "Behavior"), "Swing");
                    var direct = Get(combat, "DirectTerrain");
                    Call(direct, "Reset");
                    Console.WriteLine($"NAV COLD SWORD inspected={swordSelected} cached={Call(swing, "HasActorFrame", body.inventory[40])} " +
                        $"opening={Call(swing, "ActorOpening", body, body.inventory[40], openTarget, body.position, direct)} body={body.Center} receiver={openTarget.Center} status={Get(actor, "Status")}");
                }
                Require(body.selectedItem==40 && body.itemAnimation>0,"equally preferred sword becomes the actual native hand at close range");
                var melee=preferred.Clone();melee.MainWeapons=new[]{new CompanionWeaponPreference(ItemID.WoodenSword,0,40)};
                body.inventory[41]=new Item();body.inventory[42]=new Item();body.inventory[54]=new Item();
                Call(host,"SetBehavior",id,melee);
                foreach(var shot in Main.projectile)if(shot.active && shot.owner==body.whoAmI)shot.active=false;
                Array.Clear(openTarget.immune,0,openTarget.immune.Length);
                openTarget.Center=body.Center+new Vector2(155,0);
                float initial=body.position.X;int health=openTarget.life;
                for (int tick = 0; tick < 120 && openTarget.life == health; tick++)
                {
                    NativeCombatStep(host, body);
                    if (tick % 15 == 0 || openTarget.life < health)
                    {
                        object nav = Get(Get(actor, "Behavior"), "Navigator");
                        Console.WriteLine($"NAV MELEE tick={tick} target={openTarget.Center}/{openTarget.life} body={body.Bottom}/{body.velocity} " +
                            $"keys={body.controlLeft}/{body.controlRight}/{body.controlUseItem} slot={body.selectedItem} aim={Get(actor, "Aim")} " +
                            $"{NativeCompanionVerticalFollowChecks.PlanStatus(nav)} " +
                            $"goal={Get(nav, "lastGoal")} {NativeCompanionVerticalFollowChecks.RefinementTrace(nav)} {NativeCompanionVerticalFollowChecks.RouteTrace(nav)}");
                    }
                }
                Require(body.position.X>initial+36 && openTarget.life<health,"ordinary usable melee plan closes real distance and strikes using the native body");
                NativeRangedReposition(host,actor,body,human,openTarget,id,zero);
                NativeManaStandstill(host,body,human,openTarget,id,zero);
                NativeSummonHands(host,body,openTarget,id,zero);
                Console.WriteLine("PASS companion combat selection: blocked near receiver, actual far arrow hit, own ammo/fallback/restock, preference stability and native melee approach.");
            }
            finally
            {
                wallTarget.active=openTarget.active=false;
                Array.Copy(items,body.inventory,items.Length);
                foreach(var shot in Main.projectile)if(shot.active && shot.owner==body.whoAmI)shot.active=false;
            }
        }

        private static void CheckAutomaticTools(object host,Player body,Type itemRules)
        {
            var automatic=itemRules.GetMethod("AutomaticWeapon",Flags);
            bool Admitted(Item item) => (bool)automatic.Invoke(null,new object[]{item});
            Require(!Admitted(new Item(ItemID.AdamantiteDrill)) && !Admitted(new Item(ItemID.WoodenArrow)),
                "channel tools and ammo are not automatic contact swings");
            var aim=host.GetType().GetMethod("TryToolSwingAim",Flags);
            var reach=(TileReachCheckSettings)Call(host,"ActorTileReach",body);
            foreach(int type in new[]{ItemID.CopperPickaxe,2786,3522})
            {
                var item=new Item(type);
                Require(Admitted(item),"automatic contact weapon available "+type);
                foreach(int side in new[]{-1,1})
                {
                    object[] args={body,item,body.Center+new Vector2(side*16,0),null};
                    Require((bool)aim.Invoke(host,args),"loaded cursor outside tool reach "+type);
                    var point=((Vector2)args[3]).ToTileCoordinates();
                    Require(Main.tile[point.X,point.Y]!=null && Math.Sign(point.X*16+8-body.Center.X)==side &&
                        !body.IsInTileInteractionRange(point.X,point.Y,TileReachCheckSettings.Simple,item.tileBoost) &&
                        !body.IsInTileInteractionRange(point.X,point.Y,reach,item.tileBoost),
                        "a nearby enemy keeps facing while neither native nor personal range can mine "+type);
                }
            }
        }

        private static void NativeRangedReposition(object host,object actor,Player body,Player human,NPC target,Guid id,CompanionBehavior preferences)
        {
            // Keep both the incoming body and its chosen firing position within
            // the stock 40-tile player boundary of this 160-tile test world.
            const int wall=113;
            var upper=Main.tile[wall,71];var lower=Main.tile[wall,72];
            var harmony=new Harmony("JueMingR.Tests.CompanionBasicReposition");
            var aim=host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.HostAttackAim",true);
            var previousBehavior=Get(actor,"Behavior");
            basicRangedBody=body;
            harmony.Patch(aim.GetMethod("ActorSolution",Flags),prefix:new HarmonyMethod(typeof(NativeCompanionNavigationChecks),nameof(UseBasicGeometry)));
            try
            {
                TileAt(wall,71,TileID.Stone);TileAt(wall,72,TileID.Stone);
                var start=new Vector2(wall*16-body.width-28,73*16-body.height);
                body.position=human.position=start;
                body.velocity=Vector2.Zero;body.releaseJump=true;body.releaseUseItem=true;
                body.itemAnimation=body.itemTime=body.reuseDelay=0;body.channel=false;
                body.inventory[40]=new Item();body.inventory[41]=new Item(ItemID.WoodenBow);
                body.inventory[54]=new Item(ItemID.WoodenArrow){stack=20};
                body.selectedItemState.Select(41);
                foreach(var shot in Main.projectile)if(shot.active && shot.owner==body.whoAmI)shot.active=false;
                InitializeTarget(target,8,body.Center+new Vector2(150,0));target.damage=0;
                Set(actor,"Behavior",Activator.CreateInstance(previousBehavior.GetType(),true));
                Call(Get(actor,"Combat"),"Reset");
                var select=preferences.Clone();select.MainWeapons=new[]{new CompanionWeaponPreference(ItemID.WoodenBow,0,41)};
                Call(host,"SetBehavior",id,select);
                int untouched = target.life;
                // Establish the blocked outcome with a native reference use
                // from this same body and shape before the auto policy can
                // suppress the doomed shot. The bow, ammo and NPC are the
                // actual instances used again after the native jump.
                Set(actor, "Target", null); Set(actor, "Aim", target.Center);
                body.controlUseItem = true;
                body.ItemCheck();
                var blockedShot = Main.projectile.FirstOrDefault(p => p.active && p.owner == body.whoAmI && p.type == ProjectileID.WoodenArrowFriendly);
                Require(blockedShot != null, "native reference hand births a real ordinary arrow at the blocked pose");
                int blockedKey = (int)blockedShot.key;
                body.controlUseItem = false;
                for (int step = 0; step < 32 && ((blockedShot.active && (int)blockedShot.key == blockedKey) || body.itemAnimation > 0 || body.itemTime > 0); step++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    body.ItemCheck();
                    UpdateOwnedShots(body);
                }
                Require(!blockedShot.active && Math.Abs(blockedShot.Center.X - wall * 16) <= blockedShot.width + 8 && target.life == untouched,
                    $"the native reference arrow retires at the low wall without touching the live receiver: {blockedShot.position}, active={blockedShot.active}, life={target.life}");
                body.inventory[54].stack = 20;
                NativeCombatStep(host,body);
                Require(body.inventory[54].stack==20,"an initially blocked low-wall shot preserves real ammo");
                float peak=body.position.Y;
                object behavior = Get(actor, "Behavior");
                object movement = Get(behavior, "Navigator");
                for(int tick=0;tick<105 && body.inventory[54].stack==20;tick++)
                {
                    NativeCombatStep(host,body);
                    peak=Math.Min(peak,body.position.Y);
                }
                Require(body.inventory[54].stack<20 && peak<start.Y-9 &&
                    Main.projectile.Any(p=>p.active && p.owner==body.whoAmI && p.type==ProjectileID.WoodenArrowFriendly),
                    "the only target cannot spend ammo until a real local takeoff opens a native shot: position="+body.position+" peak="+peak+" start="+start+" status="+Get(actor,"Status")+
                    " " + NativeCompanionVerticalFollowChecks.PlanStatus(movement));
                for (int tick = 0; tick < 82 && target.life == untouched; tick++) NativeCombatStep(host, body);
                Require(target.life < untouched && ReferenceEquals(Main.npc[target.whoAmI], target),
                    "after changing stand, the owned native arrow damages the very same receiver that the reference arrow could not hit");
                Console.WriteLine($"PASS blocked low wall: original arrow {blockedKey} died at wall; real jump delta={start.Y - peak}, same receiver lost {untouched - target.life}.");
            }
            finally
            {
                basicRangedBody=null;harmony.UnpatchAll(harmony.Id);
                Main.tile[wall,71]=upper;Main.tile[wall,72]=lower;
                body.inventory[41]=new Item();body.inventory[54]=new Item();
                Set(actor,"Behavior",previousBehavior);
                foreach(var shot in Main.projectile)if(shot.active && shot.owner==body.whoAmI)shot.active=false;
            }
        }

        private static void NativeManaStandstill(object host,Player body,Player human,NPC target,Guid id,CompanionBehavior preferences)
        {
            // The bow proof ends at the first shot, while the real leap and
            // its momentum can still be alive. Start this independent no-mana
            // case after the original body has physically settled.
            var settle = preferences.Clone();
            settle.Follow = true; settle.AttackEnabled = false;
            Call(host,"SetBehavior",id,settle);
            var incoming = body.velocity;
            int settling = 0;
            for (; settling < 140 && (body.velocity != Vector2.Zero || !Support(body)); settling++)
            {
                human.position = body.position;
                NativeCombatStep(host,body);
            }
            Require(settling < 140,"the prior actual ranged leap first lands and brakes in a supported pose: "+body.position+" "+body.velocity);
            Console.WriteLine($"NAV MANA isolated ground setup previousVelocity={incoming} settlingUpdates={settling}");
            var spell=new Item(ItemID.DiamondStaff);
            Require(spell.mana>0,"the locked test spell actually has a mana cost");
            body.inventory[40]=spell;
            body.statMana=0;body.manaRegenDelay=300;
            target.Center=body.Center+new Vector2(230,-8);
            human.position=body.position;
            var select=preferences.Clone();select.Follow=true;select.ManaRecoveryEnabled=false;
            select.MainWeapons=new[]{new CompanionWeaponPreference(spell.type,spell.prefix,40)};
            Call(host,"SetBehavior",id,select);
            bool waiting=false;
            for(int tick=0;tick<80;tick++)
            {
                NativeCombatStep(host,body);
                Require(!body.controlLeft && !body.controlRight,"a visible target with no mana does not request an unnecessary combat strafe");
                if((string)Call(host,"Status",id)=="等待魔力恢复"){waiting=true;break;}
            }
            Require(waiting && !body.controlUseItem && body.statMana<spell.mana,"resource-only denial reports mana and emits no native cast");
        }

        private static void NativeSummonHands(object host,Player body,NPC target,Guid id,CompanionBehavior preferences)
        {
            body.inventory[40]=new Item(ItemID.SlimeStaff);
            body.inventory[41]=new Item(ItemID.QueenSpiderStaff);
            body.statMana=body.statManaMax=body.statManaMax2=200;
            target.Center=body.Center+new Vector2(135,-8);
            int initialLife=target.life;
            var select=preferences.Clone();
            select.MainWeapons=new[]{new CompanionWeaponPreference(ItemID.SlimeStaff,0,40)};
            Call(host,"SetBehavior",id,select);
            Func<int,int> count=type=>Main.projectile.Count(p=>p.active && p.owner==body.whoAmI && p.type==type);
            for(int tick=0;tick<120 && count(ProjectileID.BabySlime)==0;tick++)NativeCombatStep(host,body);
            Require(count(ProjectileID.BabySlime)==1 && body.FindBuffIndex(BuffID.BabySlime)>=0,
                "native Slime Staff fills an available slot and applies its native minion buff: count="+count(ProjectileID.BabySlime)+
                " held="+body.HeldItem.type+" capacity="+body.maxMinions+" mana="+body.statMana+" status="+Call(host,"Status",id));
            select.MainWeapons=new[]{new CompanionWeaponPreference(ItemID.QueenSpiderStaff,0,41)};
            Call(host,"SetBehavior",id,select);
            for(int tick=0;tick<180 && count(ProjectileID.SpiderHiver)==0;tick++)NativeCombatStep(host,body);
            var sentry=Main.projectile.FirstOrDefault(p=>p.active && p.owner==body.whoAmI && p.type==ProjectileID.SpiderHiver);
            Require(sentry!=null,"real native sentry staff places its own turret: held="+body.HeldItem.type+" slots="+body.maxTurrets+" status="+Call(host,"Status",id));
            for(int tick=0;tick<105;tick++)NativeCombatStep(host,body);
            Require(count(ProjectileID.BabySlime)==1 && count(ProjectileID.SpiderHiver)==1 && sentry.active,
                "full minion and sentry slots keep existing native instances without automatic replacement");
            body.AddBuff(BuffID.WarTable,3600);
            for(int tick=0;tick<180 && count(ProjectileID.SpiderHiver)<2;tick++)NativeCombatStep(host,body);
            Require(body.maxTurrets==2 && count(ProjectileID.SpiderHiver)==2 && sentry.active,
                "native extra turret capacity adds a second identical sentry without replacing the first");
            var second=Main.projectile.First(p=>p.active && p.owner==body.whoAmI && p.type==ProjectileID.SpiderHiver && !ReferenceEquals(p,sentry));
            for(int tick=0;tick<150;tick++)NativeCombatStep(host,body);
            Require(count(ProjectileID.SpiderHiver)==2 && sentry.active && second.active,
                "two full native slots cause no duplicate placement or replacement after cooldown");
            Require(target.life<initialLife,"the real autonomous summons reach this receiver on their own update schedule");
            Console.WriteLine($"PASS native summons: active minion={count(ProjectileID.BabySlime)} sentries={count(ProjectileID.SpiderHiver)} autonomous damage={initialLife-target.life}.");
            body.ClearBuff(BuffID.WarTable);
        }

        private static void NativeAirEscape(object host,object actor,Player body,Player human,Guid id)
        {
            Call(host,"SetBehavior",id,new CompanionBehavior{Follow=true,AttackEnabled=false});
            Set(actor,"Behavior",Activator.CreateInstance(Get(actor,"Behavior").GetType(),true));
            for(int x=96;x<=105;x++)for(int y=65;y<73;y++)
            {
                Main.tile[x,y]=new Tile { liquid=255 };
            }
            body.position=new Vector2(100*16,66*16);
            body.velocity=new Vector2(0,2);
            body.wet=true;body.releaseJump=false;body.breath=body.breathMax/4;
            human.Center=body.Center-new Vector2(0,180);
            NativeStep(host,body);
            Require(!body.controlJump && body.releaseJump && body.velocity.Y>0 && !body.accFlipper,
                "ordinary native body falling underwater releases rejected jump for the next legal input");
            bool landed=false,tookOff=false;
            var navigator = Get(Get(actor, "Behavior"), "Navigator");
            for(int tick=0;tick<80 && !tookOff;tick++)
            {
                NativeStep(host,body);
                landed|=body.velocity.Y==0 && Support(body);
                tookOff=landed && body.controlJump && body.velocity.Y<0;
                if (tick % 20 == 0 || tookOff)
                    Console.WriteLine($"NAV AIR escape tick={tick} feet={body.Bottom}/{body.velocity} breath={body.breath} landed={landed} " +
                        $"jump={body.controlJump}/{body.releaseJump} target={Get(navigator, "lastGoal")} {NativeCompanionVerticalFollowChecks.PlanStatus(navigator)}");
            }
            Require(tookOff && body.wet && !(bool)Get(actor,"Faulted"),
                "after a real pool-bottom collision the same ordinary body can make a native jump: position="+body.position+" velocity="+body.velocity+" status="+Get(actor,"Status"));
            for(int x=96;x<=105;x++)for(int y=65;y<73;y++)Main.tile[x,y].liquid=0;
            human.Center=body.Center;
            for(int tick=0;tick<55;tick++)NativeStep(host,body);
            Require(!body.wet && !body.controlJump && body.releaseJump,
                "dry-ground transition retires the water escape hold in the real native controls");
            Console.WriteLine("PASS ordinary low-air descent, native pool-bottom jump retry and dry-land input release.");
        }

        private static void NativePetAndEventItems(object host,Player body)
        {
            var originalCursor=Main.mouseItem;
            var originalTrash=body.trashItem;
            var originalEnergy=body.inventory[52];
            var originalPet=body.miscEquips[0];var originalLight=body.miscEquips[1];
            bool petsHidden=body.hideMisc[0], lightHidden=body.hideMisc[1], ongoing=DD2Event.Ongoing;
            try
            {
                var cursor=new Item(ItemID.DD2EnergyCrystal){stack=3};Main.mouseItem=cursor;
                var energy=new Item(ItemID.DD2EnergyCrystal){stack=7};body.inventory[52]=energy;
                body.trashItem=new Item(ItemID.DD2EnergyCrystal){stack=2};
                var pet=new Item(ItemID.ZephyrFish);var light=new Item(ItemID.ShadowOrb);
                body.miscEquips[0]=pet;body.miscEquips[1]=light;body.hideMisc[0]=body.hideMisc[1]=false;
                DD2Event.Ongoing=true;
                for(int tick=0;tick<6;tick++)NativeCombatStep(host,body);
                Require(energy.stack==7 && body.trashItem.stack==2,"active native Old One's Army keeps the actual actor energy");
                foreach(var equipment in new[]{pet,light})
                    Require(body.FindBuffIndex(equipment.buffType)>=0 &&
                        Main.projectile.Any(p=>p.active && p.owner==body.whoAmI && p.type==equipment.shoot && !p.isAPreviewDummy),
                        "equipped item generates its native in-world pet projectile and buff: "+equipment.type);
                DD2Event.Ongoing=false;
                NativeStep(host,body);
                Require(body.inventory[52].IsAir && body.trashItem.IsAir && ReferenceEquals(Main.mouseItem,cursor) && cursor.stack==3,
                    "ended event purges only the actor's native item slots and leaves human cursor intact");
            }
            finally
            {
                Main.mouseItem=originalCursor;body.trashItem=originalTrash;body.inventory[52]=originalEnergy;
                body.miscEquips[0]=originalPet;body.miscEquips[1]=originalLight;
                body.hideMisc[0]=petsHidden;body.hideMisc[1]=lightHidden;DD2Event.Ongoing=ongoing;
            }
            Console.WriteLine("PASS actual owned vanity/light projectiles, active/ended event energy lifetime and human cursor isolation.");
        }

        private static bool NoSave() { return false; }
        private static void NativePaladinShare(object host,Player body,Player human)
        {
            var harmony=new Harmony("JueMingR.Tests.CompanionShieldSave");
            harmony.Patch(AccessTools.Method(typeof(WorldGen),"saveToonWhilePlaying"),prefix:new HarmonyMethod(typeof(NativeCompanionNavigationChecks),nameof(NoSave)));
            try
            {
                human.position=body.position+new Vector2(35,0);
                human.team=body.team=1;
                body.statLife=body.statLifeMax=body.statLifeMax2=400;
                body.armor[3]=new Item(ItemID.PaladinsShield);
                for(int tick=0;tick<12;tick++)NativeStep(host,body);
                Require(body.hasPaladinShield && human.FindBuffIndex(BuffID.PaladinsShield)>=0,
                    "native companion equipment gives the local human its regular team buff");
                human.UpdateBuffs(human.whoAmI);
                human.statLife=100;human.statDefense=0;human.immune=false;human.immuneTime=0;
                int defenderLife=body.statLife;
                // Terraria 1.4.6+ admits sharing only for a dodgeable primary
                // hit. The native secondary hit remains undodgeable.
                if (typeof(Player).Assembly.GetName().Version >= new Version(1, 4, 6, 0))
                {
                    human.Hurt(PlayerDeathReason.ByOther(0),40,0,dodgeable:false);
                    Require(human.statLife==60 && body.statLife==defenderLife &&
                        body.hurtCooldowns[ImmunityCooldownID.PaladinsShield]==0,
                        "native undodgeable damage does not charge a nearby teammate with the Paladin shield");
                    human.statLife=100;human.immune=false;human.immuneTime=0;
                }
                human.Hurt(PlayerDeathReason.ByOther(0),40,0,dodgeable:true);
                Require(human.statLife==70 && body.statLife<defenderLife &&
                    body.hurtCooldowns[ImmunityCooldownID.PaladinsShield]>0,
                    "native human takes 75 percent and charges the single selected AI through its shield Hurt cooldown: human="+
                    human.statLife+" AI="+body.statLife+"/"+defenderLife+" aura="+human.defendedByPaladin+
                    " cooldown="+body.hurtCooldowns[ImmunityCooldownID.PaladinsShield]);

                body.armor[3]=new Item();human.armor[3]=new Item(ItemID.PaladinsShield);
                human.statLife=30;human.statLifeMax=human.statLifeMax2=100;
                human.UpdateEquips(human.whoAmI);
                for(int tick=0;tick<12;tick++)NativeStep(host,body);
                Require(!body.hasPaladinShield && human.hasPaladinShield && body.FindBuffIndex(BuffID.PaladinsShield)>=0,
                    "native human equipment in turn gives a close same-team AI the regular buff");
                body.statDefense=0;body.immune=false;body.immuneTime=0;
                int patientLife=body.statLife;
                Main.mapFullscreen=true;
                var cursor=Main.mouseItem;Main.mouseItem=new Item(ItemID.Wood){stack=3};
                body.Hurt(PlayerDeathReason.ByOther(0),160,0,dodgeable:true);
                Require(body.statLife==patientLife-120 && human.dead && !Main.mapFullscreen &&
                    ReferenceEquals(Main.mouseItem,human.inventory[58]) && ReferenceEquals(Main.LocalPlayer,human),
                    "AI takes native 75 percent; lethal recipient preserves real human death cursor and map changes after scope restoration");
                Main.mouseItem=cursor;
            }
            finally{harmony.UnpatchAll(harmony.Id);}
            Console.WriteLine("PASS native shield aura and damage transfer in both directions, including lethal human recipient ownership.");
        }

        internal static void InitializeTarget(NPC target,int slot,Vector2 center)
        {
            target.SetDefaults(NPCID.Zombie);target.whoAmI=slot;target.active=true;target.Center=center;
            target.velocity=Vector2.Zero;target.noGravity=target.noTileCollide=true;target.life=target.lifeMax=100000;
            target.aiStyle=-1;target.knockBackResist=0;
        }

        private static void NativeCombatStep(object host,Player body)
        {
            NativeStep(host,body);
            for(int i=7;i<=8;i++)if(Main.npc[i].active)Main.npc[i].UpdateNPC(i);
            UpdateOwnedShots(body);
        }
        internal static void UpdateOwnedShots(Player body)
        {
            int previous=Main.ProjectileUpdateLoopIndex;
            try
            {
                for(int i=0;i<Main.projectile.Length;i++)
                    if(Main.projectile[i].active && Main.projectile[i].owner==body.whoAmI)
                    { Main.ProjectileUpdateLoopIndex=i;Main.projectile[i].Update(i); }
            }
            finally { Main.ProjectileUpdateLoopIndex=previous; }
        }
        private static void NativeStep(object host,Player body)
        {
            NativeQuickItemChecks.BeginWorldStep();
            body.Update(body.whoAmI);
            Call(host, "Update", (ulong)Main.GameUpdateCount);
        }
        private static long TimedNativeStep(object host, Player body)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            NativeStep(host, body);
            return System.Diagnostics.Stopwatch.GetTimestamp() - start;
        }
        private static double Milliseconds(long ticks) => ticks * 1000d / System.Diagnostics.Stopwatch.Frequency;
    }
}
