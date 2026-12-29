using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionFishingOpeningChecks
    {
        // Reuses the normal seat, body, rod and projectile stages after the
        // wire scenario has captured, but not yet delivered, its response.
        internal sealed class LateWireSeat : IDisposable
        {
            private static readonly Point Chair = new Point(70, 50);
            private readonly object host, actor;
            private readonly Player owner, body;
            private readonly Tile[,] tiles;
            private readonly AnchoredEntitiesCollection seats;
            private readonly Item earring;
            private readonly Vector2 requested;
            private int previousKey;

            internal LateWireSeat(object host, object actor, Player owner, Player body)
            {
                this.host = host; this.actor = actor; this.owner = owner; this.body = body;
                // The wire fixture already initialized and locked native
                // tile data. Add only the fishing assets this later stage uses.
                var drops = new Terraria.GameContent.FishDropRules.FishDropRuleList();
                new Terraria.GameContent.FishDropRules.GameContentFishDropPopulator(drops).Populate();
                Main.FishDropsDB = drops;
                Main.instance.ChumBucketProjectileHelper = new ChumBucketProjectileHelper();
                seats = Main.sittingManager;
                Main.sittingManager = new AnchoredEntitiesCollection();
                tiles = Main.tile;
                Main.tile = (Tile[,])tiles.Clone();
                for (int x = 42; x < 87; x++)
                    for (int y = 45; y < 78; y++) Main.tile[x, y] = new Tile();
                for (int x = 42; x < 73; x++) NativeToolsChecks.Tile(x, 51, TileID.Stone);
                for (int x = 74; x <= 84; x++)
                    for (int y = 54; y < 75; y++) Main.tile[x, y].liquid = 255;
                var top = Main.tile[Chair.X, Chair.Y - 1];
                var bottom = Main.tile[Chair.X, Chair.Y];
                top.active(true); top.type = TileID.Chairs; top.frameX = 18;
                bottom.active(true); bottom.type = TileID.Chairs; bottom.frameX = 18; bottom.frameY = 18;
                Require(PlayerSittingHelper.GetSittingTargetInfo(owner, Chair.X, Chair.Y, out _, out Vector2 seat, out _, out _),
                    "the later fishing request uses a genuine native chair");
                owner.Bottom = seat + new Vector2(-8, 0);
                owner.velocity = Vector2.Zero;
                owner.controlLeft = owner.controlRight = owner.controlDown = owner.controlUp = owner.controlJump = false;
                owner.sitting.SitDown(owner, Chair.X, Chair.Y);
                Require(owner.sitting.isSitting, "the owner is seated when reopening the real fishing activity");
                requested = owner.Bottom;
                body.velocity = Vector2.Zero;
                body.ResetFallDamage();
                body.inventory[0] = new Item(ItemID.WoodFishingPole);
                body.inventory[55] = new Item(ItemID.Worm) { stack = 30 };
                body.inventory[12] = earring = new Item(ItemID.AnglerEarring);
            }

            internal void BeforeArrival(object activity)
            {
                Require((Point)Get(activity, "Seat") == Chair && (Vector2)Get(activity, "RequestedFeet") == requested,
                    "the reopening records the real chair and the owner's latest feet");
                owner.sitting.SitUp(owner, multiplayerBroadcast: false);
                owner.Bottom = new Vector2(880, requested.Y);
                Projectile wet = null;
                for (int frame = 0; frame < 360 && wet == null; frame++)
                {
                    Step();
                    wet = NativeCompanionFishingLineChecks.WetBobber(body);
                }
                Require(wet != null && body.sitting.isSitting && body.Bottom == requested &&
                    body.armor.Any(item => ReferenceEquals(item, earring)),
                    "the newer activity genuinely sits, equips its loan and reaches liquid before the delayed original reply: " +
                    BodyState() + " search=" + GetOptional(activity, "Status") + " wet=" + wet?.Center);
                previousKey = (int)wet.key;
            }

            internal void AfterArrival(object activity)
            {
                Require((Point)Get(activity, "Seat") == Chair && (Vector2)Get(activity, "RequestedFeet") == requested &&
                    !body.sitting.isSitting && !(bool)Get(activity, "Hold") && GetOptional(activity, "Water") == null,
                    "the displacement invalidates the newer body's old pose and water only, preserving its requested chair");
                bool restored = false;
                Projectile wet = null;
                for (int frame = 0; frame < 480; frame++)
                {
                    Step();
                    restored |= ReferenceEquals(body.inventory[12], earring);
                    wet = NativeCompanionFishingLineChecks.WetBobber(body);
                    if (wet != null && (int)wet.key != previousKey) break;
                }
                var pool = new Rectangle(74 * 16, 54 * 16, 11 * 16, 21 * 16);
                bool retired = !Main.projectile.Any(p => p.active && p.bobber && p.owner == body.whoAmI && (int)p.key == previousKey);
                // Native liquid contact uses the bobber's body rectangle.
                // Its center can still be outside at the first wet update.
                Require(wet != null && (int)wet.key != previousKey && restored && body.sitting.isSitting && body.Bottom == requested &&
                    wet.Hitbox.Intersects(pool) && retired,
                    "the original gear handback and old bobber finish before returning to the same native chair and casting another wet line: " +
                    BodyState() + " wet=" + wet?.Hitbox + " restored=" + restored + " oldRetired=" + retired);
                Console.WriteLine($"PASS late automatic wire arrival returns to chair {body.Bottom}; gear handback={restored}; " +
                    $"old bobber {previousKey} retired={retired}; new native wet bobber {(int)wet.key} hitbox={wet.Hitbox} intersects pool={pool}.");
            }

            private void Step()
            {
                Main.sittingManager.ClearPlayerAnchors();
                NativeQuickItemChecks.BeginWorldStep();
                // Keep the already-attached wire fixture's actual session.
                // Its temporary server/client table swaps are not a new world.
                Call(host, "Update", (ulong)Main.GameUpdateCount);
                NativeCompanionFishingLineChecks.UpdateActorsAndProjectiles(body);
                Require(ReferenceEquals(Call(host, "Owned", body), actor) && (bool)Get(actor, "Ready") &&
                    !(bool)Get(actor, "Closing") && !(bool)Get(actor, "Faulted"), "the connected actor remains live during native fishing updates: " + BodyState());
            }

            private string BodyState() => "status=" + Get(actor, "Status") + " lastUpdate=" + Get(actor, "LastUpdate") +
                " mode=" + Main.netMode + " slot=" + body.whoAmI + " feet=" + body.Bottom +
                " sitting=" + body.sitting.isSitting + " failure=" + GetOptional(actor, "TerminalFailure");

            public void Dispose()
            {
                if (owner.sitting.isSitting) owner.sitting.SitUp(owner, multiplayerBroadcast: false);
                Main.sittingManager = seats;
                Main.tile = tiles;
            }
        }

        internal static void Run(object context, object host, object input, Player actor, Player other,
            CompanionProfile profile, CompanionProfile otherProfile)
        {
            var owner = Main.LocalPlayer;
            var savedSeats = Main.sittingManager;
            var savedOwnerPosition = owner.position;
            var savedOwnerDirection = owner.direction;
            var savedTiles = Main.tile;
            var savedMap = Main.Map;
            int savedWidth = Main.maxTilesX;
            float savedLeft = Main.leftWorld, savedTop = Main.topWorld, savedRight = Main.rightWorld, savedBottom = Main.bottomWorld;
            Main.sittingManager = new AnchoredEntitiesCollection();
            bool Toggle(Guid ownerId, Guid id, bool active) => (bool)Call(host, "SetFishing", ownerId, id, active);
            void Step()
            {
                Main.sittingManager.ClearPlayerAnchors();
                owner.sitting.UpdateSitting(owner);
                NativeCompanionFishingLineChecks.Step(context, input, actor, other);
            }

            try
            {
                Require(Toggle(otherProfile.OwnerId, otherProfile.Id, false), "finish other role's original test cast");
                for (int frame = 0; frame < 120 && NativeCompanionFishingLineChecks.OwnedBobber(other) != null; frame++) Step();
                Require(NativeCompanionFishingLineChecks.OwnedBobber(other) == null, "prior native line retires before the terrain fixture changes");
                // Original BordersMovement reserves 640 pixels on both
                // sides. A real landing at X=1480 needs a wider tile world
                // than the earlier 120-tile inventory/rod fixture.
                Main.maxTilesX = 160;
                Main.tile = new Tile[Main.maxTilesX, Main.maxTilesY];
                Main.Map = new Terraria.Map.WorldMap(Main.maxTilesX, Main.maxTilesY);
                for (int x = 0; x < Main.maxTilesX; x++) for (int y = 0; y < Main.maxTilesY; y++) Main.tile[x, y] = new Tile();
                Main.leftWorld = Main.topWorld = 0;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.bottomWorld = Main.maxTilesY * 16;
                for (int x = 37; x < 55; x++) NativeToolsChecks.Tile(x, 48, TileID.Stone);
                for (int y = 46; y <= 74; y++) NativeToolsChecks.Tile(55, y, TileID.Stone);
                for (int x = 59; x <= 61; x++) for (int y = 52; y < 79; y++) Main.tile[x, y].liquid = 255;
                for (int x = 64; x <= 69; x++) for (int y = 53; y < 71; y++) Main.tile[x, y].liquid = 255;
                for (int x = 87; x <= 94; x++) NativeToolsChecks.Tile(x, 48, TileID.Stone);
                for (int x = 96; x <= 103; x++) for (int y = 51; y < 65; y++) Main.tile[x, y].liquid = 255;

                var top = Main.tile[50, 46];
                var bottom = Main.tile[50, 47];
                top.active(true); top.type = TileID.Chairs; top.frameX = 18;
                bottom.active(true); bottom.type = TileID.Chairs; bottom.frameX = 18; bottom.frameY = 18;
                Require(PlayerSittingHelper.GetSittingTargetInfo(owner, 50, 47, out _, out Vector2 seat, out _, out _),
                    "fixture uses a real east-facing chair at the edge of the bank");
                owner.Bottom = seat + new Vector2(-8, 0);
                owner.velocity = Vector2.Zero;
                owner.controlLeft = owner.controlRight = owner.controlUp = owner.controlDown = owner.controlJump = false;
                owner.sitting.SitDown(owner, 50, 47);
                Require(owner.sitting.isSitting, "owner really occupies the chair before the mode is enabled");
                actor.Bottom = seat + new Vector2(-72, 0);
                actor.velocity = Vector2.Zero;
                other.Bottom = seat + new Vector2(-130, 0);
                other.velocity = Vector2.Zero;
                var role = Call(host, "Owned", actor);
                Require(Toggle(profile.OwnerId, profile.Id, true), "normal fishing command captures the actual occupied chair");
                object activity = Get(role, "Fishing");
                for (int frame = 0; frame < 180 && actor.chatOverhead.chatText != "椅子让一下，我要坐"; frame++) Step();
                Require(actor.chatOverhead.chatText == "椅子让一下，我要坐" && owner.sitting.isSitting && !actor.sitting.isSitting &&
                    NativeCompanionFishingLineChecks.OwnedBobber(actor) == null,
                    "fishing actor navigates to an occupied chair, asks from its own identity, and waits: " + Get(role, "Status"));
                owner.sitting.SitUp(owner, multiplayerBroadcast: false);
                owner.Bottom = new Vector2(92 * 16 + 8, 48 * 16);

                Projectile first = null;
                for (int frame = 0; frame < 320 && (first == null || !(bool)Get(activity, "Reported")); frame++)
                {
                    Step();
                    first = NativeCompanionFishingLineChecks.WetBobber(actor);
                }
                Require(actor.sitting.isSitting && actor.Bottom == seat && ReferenceEquals(Get(role, "Fishing"), activity),
                    "the actor takes the original native chair after the owner walks away: " + Get(role, "Status"));
                Require(first != null && first.Center.X >= 59 * 16 && first.Center.X < 62 * 16 && (bool)Get(activity, "Reported") &&
                    actor.chatOverhead.chatText.EndsWith("正在水中钓鱼。", StringComparison.Ordinal),
                    "real rod use crosses above the blocking wall, enters its selected pool and reports from the seated actor: " + Get(role, "Status"));

                int firstKey = (int)first.key;
                NativeCompanionFishingLineChecks.DefineBite(first, ItemID.Bass);
                Projectile next = null;
                for (int frame = 0; frame < 220; frame++)
                {
                    Step();
                    next = NativeCompanionFishingLineChecks.WetBobber(actor);
                    if (next != null && (int)next.key != firstKey) break;
                }
                Require(next != null && (int)next.key != firstKey && actor.sitting.isSitting && actor.Bottom == seat,
                    "native pull and replacement cast leave the seated actor on the fixed chair");
                Console.WriteLine("PASS AI fishing occupied chair, actor chat, original seat after owner moves, actual cast over stone into water, and seated recast.");

                Vector2 originalCircle = (Vector2)Get(Get(activity, "Water"), "Center");
                int previousKey = (int)next.key;
                var cast = Get(activity, "Cast");
                for (int x = 59; x <= 61; x++) for (int y = 75; y < 79; y++) Main.tile[x, y].liquid = 0;
                Func<int, int, Tile> read = (x, y) => Main.tile[x, y];
                Require((bool)Call(cast, "TerrainCurrent", read), "the edit is below the unchanged waterline and outside the successful cast's terrain reads");
                Projectile movedPool = null;
                for (int frame = 0; frame < 480; frame++)
                {
                    Step();
                    movedPool = NativeCompanionFishingLineChecks.WetBobber(actor);
                    if (movedPool != null && (int)movedPool.key != previousKey && movedPool.Center.X >= 64 * 16) break;
                }
                Require(movedPool != null && (int)movedPool.key != previousKey && movedPool.Center.X >= 64 * 16 && movedPool.Center.X < 70 * 16 &&
                    (Vector2)Get(Get(activity, "Water"), "Center") == originalCircle && actor.sitting.isSitting && actor.Bottom == seat,
                    "pure deep drainage retires the old line and reaches the next real pond from the same chair and circle: " + Get(role, "Status"));
                Console.WriteLine("PASS deep drain outside the 20-tile circle forces native re-cast into the next qualified water body.");

                int removedSeatKey = (int)movedPool.key;
                top.ClearEverything();
                bottom.ClearEverything();
                for (int frame = 0; frame < 180 && movedPool.active && (int)movedPool.key == removedSeatKey; frame++) Step();
                Require((!movedPool.active || (int)movedPool.key != removedSeatKey) && !actor.sitting.isSitting &&
                    GetOptional(activity, "Seat") == null && ReferenceEquals(Get(role, "Fishing"), activity),
                    "removing the occupied original chair retires its real bobber and keeps the same fishing activity: " + Get(role, "Status"));
                Console.WriteLine("PASS actual chair removal retires the old native bobber without ending fishing.");

                var settings = ((CompanionProfile)Get(role, "Profile")).Behavior;
                settings.TeleportStopsFishing = false;
                Require((bool)Call(host, "SetBehavior", profile.Id, settings), "retain-fishing recall preference saved through its normal entry");
                var potion = actor.inventory[38] = new Item(ItemID.WormholePotion) { stack = 2 };
                Require((bool)Call(host, "TryManualRecall", profile.Id) && actor.teleportStyle == 3,
                    "ordinary recall moves the fishing actor through the original teleport");
                object relocated = Get(role, "Fishing");
                Require(!ReferenceEquals(relocated, activity) && (Vector2)Get(relocated, "RequestedFeet") == actor.Bottom &&
                    GetOptional(relocated, "Seat") == null && ReferenceEquals(actor.inventory[38], potion) && potion.stack == 2,
                    "retaining the mode starts new fishing at the actual landing and drops the old chair without consuming the potion");
                Projectile atLanding = null;
                for (int frame = 0; frame < 300; frame++)
                {
                    Step();
                    atLanding = NativeCompanionFishingLineChecks.WetBobber(actor);
                    if (atLanding != null && atLanding.Center.X >= 96 * 16 && (bool)Get(relocated, "Reported")) break;
                }
                Require(atLanding != null && atLanding.Center.X >= 96 * 16 && atLanding.Center.X < 104 * 16 && (bool)Get(relocated, "Reported"),
                    "retained mode searches and actually casts into the new pool outside the old fishing circle: " + Get(role, "Status") +
                    " feet=" + actor.Bottom + " velocity=" + actor.velocity + " target=" + Get(relocated, "FeetGoal") +
                    " supported=" + Get(Get(Get(role, "Behavior"), "Navigator"), "Supported") + " hold=" + Get(relocated, "Hold") +
                    " rightBoundary=" + Main.rightWorld + " wet=" + atLanding?.Center);
                VerifyStandingReturn(Step, role, actor, relocated, "narrow", sustained: false);
                VerifyStandingReturn(Step, role, actor, relocated, "narrow", sustained: true);
                // Extend only the escape side. The request, pool and native
                // body carry through all four encounters without a reset.
                for (int x = 72; x < 87; x++) NativeToolsChecks.Tile(x, 48, TileID.Stone);
                VerifyStandingReturn(Step, role, actor, relocated, "open", sustained: false);
                VerifyStandingReturn(Step, role, actor, relocated, "open", sustained: true);
                for (int x = 72; x < 87; x++) Main.tile[x, 48].ClearEverything();
                VerifyStandingDefense(Step, host, role, profile, actor, other, relocated);

                settings = ((CompanionProfile)Get(role, "Profile")).Behavior;
                settings.TeleportStopsFishing = true;
                Require((bool)Call(host, "SetBehavior", profile.Id, settings), "stop-fishing recall preference saved through its normal entry");
                owner.Bottom -= new Vector2(64, 0);
                var beforeStopRecall = actor.position;
                Require((bool)Call(host, "TryManualRecall", profile.Id) && actor.position != beforeStopRecall && GetOptional(role, "Fishing") == null &&
                    ((CompanionProfile)Get(role, "Profile")).Behavior.Follow && ReferenceEquals(actor.inventory[38], potion) && potion.stack == 2,
                    "second ordinary recall stops fishing and resumes owner follow with the potion still untouched");
                Console.WriteLine("PASS AI fishing both ordinary recall arrivals, new landing request and stop-to-follow.");

                // Cancel during a real airborne return. Keep a reachable
                // follow target well outside the old fishing tolerance.
                for (int x = 72; x < 87; x++) NativeToolsChecks.Tile(x, 48, TileID.Stone);
                Require(Toggle(profile.OwnerId, profile.Id, true), "start another standing activity for manual stop");
                for (int i = 0; i < 360 && NativeCompanionFishingLineChecks.WetBobber(actor) == null; i++) Step();
                var stopped = Get(role, "Fishing");
                Vector2 bank = owner.Bottom;
                DisplaceStanding(Step, role, actor, stopped, "manual stop", sustained: false);
                Step();
                Require(actor.controlRight && actor.Bottom.Y < bank.Y && !(bool)Get(stopped, "Hold"),
                    "the real body has begun steering back before manual stop");
                owner.Bottom -= new Vector2(160, 0);
                Require(Toggle(profile.OwnerId, profile.Id, false), "manual stop admitted mid-return");
                bool followed = false;
                for (int i = 0; i < 240; i++)
                {
                    Step();
                    Require(GetOptional(role, "Fishing") == null, "the interrupted request must stay retired");
                    if (NativeCompanionFishingLineChecks.OwnedBobber(actor) == null && actor.controlLeft) followed = true;
                }
                Require(followed && NativeCompanionFishingLineChecks.OwnedBobber(actor) == null &&
                    actor.Bottom.Y == bank.Y && Math.Abs(actor.Bottom.X - owner.Bottom.X) <= 48,
                    $"manual stop retires the native line and returns to owner follow: {actor.Bottom} owner={owner.Bottom}");
                Console.WriteLine($"PASS standing fishing stop during return: bank={bank} feet={actor.Bottom} owner={owner.Bottom}");
                owner.Bottom = bank;
                Require(Toggle(profile.OwnerId, profile.Id, true), "start another ordinary standing activity for the death boundary");
                Projectile beforeDeath = null;
                for (int frame = 0; frame < 360 && beforeDeath == null; frame++)
                {
                    Step();
                    beforeDeath = NativeCompanionFishingLineChecks.WetBobber(actor);
                }
                Require(beforeDeath != null && GetOptional(role, "Fishing") != null, "actor has a real line before native death");
                actor.KillMe(PlayerDeathReason.ByCustomReason("fixture active AI fishing death"), 999, 0);
                Require(actor.dead && GetOptional(role, "Fishing") == null && NativeCompanionFishingLineChecks.OwnedBobber(actor) == null,
                    "real death ends the fishing activity and retires that actor's original bobber");
                for (int frame = 0; frame < 240 && actor.dead; frame++) Step();
                Require(!actor.dead && !actor.sitting.isSitting && GetOptional(role, "Fishing") == null &&
                    ((CompanionProfile)Get(role, "Profile")).Behavior.Follow,
                    "normal native revival resumes following without recreating the previous fishing activity");
                Console.WriteLine("PASS native death with wet line and native revive to follow.");
            }
            finally
            {
                if (owner.sitting.isSitting) owner.sitting.SitUp(owner, multiplayerBroadcast: false);
                Toggle(profile.OwnerId, profile.Id, false);
                owner.position = savedOwnerPosition;
                owner.direction = savedOwnerDirection;
                Main.sittingManager = savedSeats;
                Main.maxTilesX = savedWidth;
                Main.tile = savedTiles;
                Main.Map = savedMap;
                Main.leftWorld = savedLeft; Main.topWorld = savedTop; Main.rightWorld = savedRight; Main.bottomWorld = savedBottom;
            }
        }

        private static void DisplaceStanding(Action step, object role, Player actor, object activity, string scenario, bool sustained)
        {
            Vector2 feet = actor.Bottom;
            var navigator = Get(Get(role, "Behavior"), "Navigator");
            Require((bool)Get(activity, "Hold") && NativeCompanionFishingLineChecks.WetBobber(actor) != null,
                "standing with a live wet line before " + scenario);
            const int slot = 115;
            var previous = Main.npc[slot];
            bool moved = false, evaded = false;
            try
            {
                var enemy = Main.npc[slot] = new NPC { whoAmI = slot, active = true, position = actor.position + new Vector2(7, 0),
                    width = 28, height = 42, damage = 1, life = 20, lifeMax = 20 };
                for (int frame = 0; frame < 24 && (!moved || sustained && frame < 12); frame++)
                {
                    if (sustained) enemy.position = actor.position + new Vector2(7, 0);
                    step();
                    moved |= Vector2.DistanceSquared(actor.Bottom, feet) > 8 * 8;
                    bool avoiding = (bool)Get(navigator, "TemporaryControl") && actor.controlLeft;
                    evaded |= avoiding;
                    if (sustained) Require(avoiding, $"danger retains movement during {scenario} at {frame}: {actor.Bottom}");
                }
            }
            finally { Main.npc[slot] = previous; }
            Require(moved && evaded && ReferenceEquals(Get(role, "Fishing"), activity),
                "real nearby danger displaces a standing body with active evasion and retains the request: " + scenario);
        }

        private static void VerifyStandingReturn(Action step, object role, Player actor, object activity, string bank, bool sustained)
        {
            Vector2 feet = actor.Bottom;
            Vector2 center = (Vector2)Get(Get(activity, "Water"), "Center");
            Vector2 request = (Vector2)Get(activity, "RequestedFeet");
            var navigator = Get(Get(role, "Behavior"), "Navigator");
            var line = Get(role, "FishingLine");
            string scenario = bank + (sustained ? " pursuit" : " contact");
            DisplaceStanding(step, role, actor, activity, scenario, sustained);
            Vector2 displaced = actor.Bottom;
            var selector = navigator.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionStepSelector", true);
            const System.Reflection.BindingFlags counters = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var peak = selector.GetProperty("WorstStepsPerTick", counters);
            if (peak != null) selector.GetMethod("ResetWorst", counters).Invoke(null, null);
            bool returning = false;
            var pool = new Rectangle(96 * 16, 51 * 16, 8 * 16, 14 * 16);
            for (int frame = 0; frame < 240; frame++)
            {
                step();
                returning |= actor.controlRight && !(bool)Get(navigator, "TemporaryControl");
                var bobber = NativeCompanionFishingLineChecks.WetBobber(actor);
                // A replacement projectile can reach water on the update
                // immediately before the actor observes its new wet key.
                if ((bool)Get(activity, "Hold") && bobber != null && bobber.Center.X >= 96 * 16 && (bool)Get(line, "Confirmed") &&
                    (string)Get(role, "Status") == "正在钓鱼") break;
            }
            // Debug exposes the shared two-body peak. Keep the ordinary
            // selector budget, with no counter claim for Release.
            if (peak != null)
            {
                int steps = (int)peak.GetValue(null);
                Require(steps > 0 && steps <= 1200, $"bounded return forecast for {scenario}: {steps}");
                Console.WriteLine($"WORKLOAD standing fishing {scenario} peakForecastSteps={steps}");
            }
            var wet = NativeCompanionFishingLineChecks.WetBobber(actor);
            Require(returning && ReferenceEquals(Get(role, "Fishing"), activity) && (bool)Get(activity, "Hold") &&
                (Vector2)Get(activity, "FeetGoal") == request && (Vector2)Get(activity, "RequestedFeet") == request &&
                (bool)Get(navigator, "Supported") && actor.Bottom.Y == request.Y && Math.Abs(actor.Bottom.X - request.X) <= 14 &&
                (Vector2)Get(Get(activity, "Water"), "Center") == center && wet != null && wet.Hitbox.Intersects(pool) &&
                ReferenceEquals(Get(line, "CastActivity"), activity) && (bool)Get(line, "Confirmed") && (string)Get(role, "Status") == "正在钓鱼",
                "the standing body returns to its fixed area and resumes a real line once danger clears: " + scenario +
                $" feet={feet}->{displaced}->{actor.Bottom}, returning={returning} goal={Get(activity, "FeetGoal")}, status={Get(role, "Status")}, " +
                $"supported={Get(navigator, "Supported")} confirmed={Get(line, "Confirmed")} " +
                $"held={Get(activity, "Hold")}, water={center}->{Get(Get(activity, "Water"), "Center")}, " +
                $"wet={NativeCompanionFishingLineChecks.WetBobber(actor)?.Center}, velocity={actor.velocity}");
            Console.WriteLine($"PASS standing fishing {scenario} feet={feet}->{displaced}->{actor.Bottom} wet={wet.Center} status={Get(role, "Status")}");
        }

        private static void VerifyStandingDefense(Action step, object host, object role, CompanionProfile profile,
            Player actor, Player other, object activity)
        {
            const int wallX = 90, evadeWallX = 94, nearSlot = 115, distantSlot = 116, bowSlot = 41, arrowSlot = 56;
            var settings = ((CompanionProfile)Get(role, "Profile")).Behavior;
            var oldSettings = settings.Clone();
            settings.AttackEnabled = false;
            settings.Fishing = new FishingOptions(loadout: true);
            settings.MainWeapons = new[] { new CompanionWeaponPreference(ItemID.WoodenBow, 0, bowSlot) };
            int daily = actor.CurrentLoadoutIndex;
            int fishing = (daily + 2) % actor.Loadouts.Length;
            Item dailyArmor = new Item(ItemID.CopperHelmet);
            Item fishingAccessory = new Item(ItemID.AnglerEarring);
            actor.armor[0] = dailyArmor;
            actor.Loadouts[fishing].Armor[0] = new Item(ItemID.AnglerHat);
            actor.Loadouts[fishing].Armor[3] = fishingAccessory;
            actor.inventory[bowSlot] = new Item(ItemID.WoodenBow);
            actor.inventory[arrowSlot] = new Item(ItemID.WoodenArrow) { stack = 30 };
            Require((bool)Call(host, "SetBehavior", profile.Id, settings), "start the ordinary main weapon and automatic fishing loadout options");
            Projectile bobber = null;
            for (int frame = 0; frame < 400; frame++)
            {
                step();
                bobber = NativeCompanionFishingLineChecks.WetBobber(actor);
                if (bobber != null && actor.CurrentLoadoutIndex == fishing) break;
            }
            var gear = Get(Get(role, "FishingLine"), "Gear");
            Require(bobber != null && actor.CurrentLoadoutIndex == fishing && ReferenceEquals(actor.armor[3], fishingAccessory),
                "the fishing group keeps its actual Angler Earring and native bobber before threats are introduced: " +
                $"actual={actor.CurrentLoadoutIndex} desired={fishing} armor={actor.armor[3].type} staged={actor.Loadouts[fishing].Armor[3].type} " +
                $"strategy={Get(gear, "Strategy")} next={Get(gear, "NextPlan")} tick={Main.GameUpdateCount} " +
                $"hold={Get(activity, "Hold")} wet={bobber?.key} held={actor.selectedItem}/{actor.itemAnimation}/{actor.itemTime} " +
                $"status={Get(role, "Status")} feet={actor.Bottom}");
            settings.AttackEnabled = true;
            Require((bool)Call(host, "SetBehavior", profile.Id, settings), "turn on the ordinary Attack setting after native fishing is established");
            var center = (Vector2)Get(Get(activity, "Water"), "Center");
            var feet = actor.Bottom;
            int peerLoadout = other.CurrentLoadoutIndex;
            for (int y = 38; y < 48; y++) NativeToolsChecks.Tile(wallX, y, TileID.Stone);
            var priorNear = Main.npc[nearSlot];
            var priorDistant = Main.npc[distantSlot];
            var priorBunny = Main.npc[117];
            var priorNet = actor.inventory[18];
            var priorTexture = Terraria.GameContent.TextureAssets.Item[ItemID.BugNet];
            var nearby = Main.npc[nearSlot] = new NPC();
            var distant = Main.npc[distantSlot] = new NPC();
            int ammo = actor.inventory[arrowSlot].stack;
            int bobberKey = (int)bobber.key;
            var groups = new List<int> { fishing };
            void RecordGroup()
            {
                if (groups[groups.Count - 1] != actor.CurrentLoadoutIndex) groups.Add(actor.CurrentLoadoutIndex);
            }
            string Trace() => $"groups={String.Join("->", groups)} feet={actor.Bottom}/{feet} " +
                $"ammo={actor.inventory[arrowSlot].stack}/{ammo} near={nearby.life} other={distant.life} " +
                $"wet={NativeCompanionFishingLineChecks.WetBobber(actor)?.key} status={Get(role, "Status")}";
            Projectile Incoming(IEntitySource source) => Main.projectile[Projectile.NewProjectile(source,
                new Vector2((evadeWallX + 1) * 16 + 8, actor.Center.Y), new Vector2(-8, 0), ProjectileID.FlamingWood, 8, 0, Main.myPlayer)];
            void CheckEvasion(IEntitySource source, string reason, Action afterBirth = null, bool keepBarrierOnReturn = false)
            {
                // The added wall is east so the body can evade left without
                // leaving the bank. Holding it through the first return
                // also exercises a real terrain-driven line change.
                for (int y = 44; y < 48; y++) NativeToolsChecks.Tile(evadeWallX, y, TileID.Stone);
                Projectile shot = null;
                try
                {
                    bool displaced = false, crossed = false;
                    shot = Incoming(source);
                    Require(shot.active && shot.hostile && !shot.friendly && !shot.tileCollide &&
                        !Collision.CanHitLine(actor.position, actor.width, actor.height, shot.position, shot.width, shot.height),
                        "native projectile passes a real shot barrier: " + reason);
                    afterBirth?.Invoke();
                    for (int frame = 0; frame < 20 && (!displaced || !crossed); frame++)
                    {
                        step();
                        RecordGroup();
                        displaced |= Vector2.DistanceSquared(actor.Bottom, feet) > 8 * 8;
                        crossed |= shot.Center.X < evadeWallX * 16;
                    }
                    if (shot.active) shot.Kill();
                    if (!keepBarrierOnReturn) for (int y = 44; y < 48; y++) Main.tile[evadeWallX, y].ClearEverything();
                    Require(crossed && displaced && groups.Count == 1 && actor.inventory[arrowSlot].stack == ammo &&
                        nearby.life == nearby.lifeMax && distant.life == distant.lifeMax && other.CurrentLoadoutIndex == peerLoadout,
                        reason + " causes real avoidance without blind attacks or switching armor: " + Trace());
                    for (int frame = 0; frame < 300; frame++)
                    {
                        step();
                        RecordGroup();
                        if ((bool)Get(activity, "Hold") && NativeCompanionFishingLineChecks.WetBobber(actor) != null) break;
                    }
                    Require((bool)Get(activity, "Hold") && NativeCompanionFishingLineChecks.WetBobber(actor) != null && groups.Count == 1,
                        "the fishing body returns to the same wet activity without switching gear after " + reason + ": " + Trace());
                    Console.WriteLine("PASS AI fishing projectile avoidance only: " + reason + ". " + Trace());
                }
                finally
                {
                    if (shot?.active == true) shot.Kill();
                    for (int y = 44; y < 48; y++) Main.tile[evadeWallX, y].ClearEverything();
                }
            }
            try
            {
                NativeCompanionNavigationChecks.InitializeTarget(nearby, nearSlot, new Vector2(wallX * 16 - 14, actor.Center.Y));
                nearby.noTileCollide = false;
                // The native body is on the other side of the stone. Its projected contact is only a threat if it can cross.
                nearby.velocity = new Vector2(8, 0);
                NativeCompanionNavigationChecks.InitializeTarget(distant, distantSlot, actor.Center + new Vector2(176, 0));
                Require(!Collision.CanHitLine(actor.position, actor.width, actor.height, nearby.position, nearby.width, nearby.height) &&
                    Collision.CanHitLine(actor.position, actor.width, actor.height, distant.position, distant.width, distant.height),
                    "fixture has a real full stone wall between the nearby NPC and the angler, and a separate open NPC");
                var allocated = NativeCompanionFishingLineChecks.GetAllocationSampler();
                long bytes = allocated?.Invoke() ?? 0;
                long started = Stopwatch.GetTimestamp();
                bool sameLine = true;
                for (int frame = 0; frame < 48; frame++)
                {
                    step();
                    RecordGroup();
                    sameLine &= (int?)NativeCompanionFishingLineChecks.WetBobber(actor)?.key == bobberKey;
                }
                double milliseconds = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                Console.WriteLine($"WORKLOAD AI fishing defense wall: frames=48 elapsedMS={milliseconds:F3} " +
                    $"allocatedBytes={(allocated == null ? "unavailable" : (allocated() - bytes).ToString())} {Trace()}");
                Require(sameLine && groups.Count == 1 && actor.inventory[arrowSlot].stack == ammo &&
                    nearby.life == nearby.lifeMax && distant.life == distant.lifeMax && other.CurrentLoadoutIndex == peerLoadout,
                    "a blocked projected-contact NPC and an unrelated visible NPC leave the exact wet line and fishing group in place without firing: " + Trace());

                nearby.velocity = Vector2.Zero;
                var blocked = Main.projectile[Projectile.NewProjectile(new EntitySource_Parent(distant),
                    new Vector2(wallX * 16 - 12, actor.Center.Y), new Vector2(7, 0), ProjectileID.DeathLaser, 8, 0, Main.myPlayer)];
                Require(blocked.active && blocked.hostile && blocked.tileCollide, "known-parent hostile shot uses real tile collision");
                for (int frame = 0; frame < 16 && blocked.active; frame++) { step(); RecordGroup(); }
                Require(!blocked.active && (int?)NativeCompanionFishingLineChecks.WetBobber(actor)?.key == bobberKey &&
                    groups.Count == 1 && actor.inventory[arrowSlot].stack == ammo && distant.life == distant.lifeMax,
                    "the actual wall stops a known-parent projectile before it can justify switching or firing: " + Trace());
                CheckEvasion(new EntitySource_WorldEvent(), "a through-wall hostile projectile with unknown source", keepBarrierOnReturn: true);
                CheckEvasion(new EntitySource_Parent(distant), "a through-wall shot whose original source disappeared and its NPC slot was reused", () =>
                {
                    var emitterCenter = distant.Center;
                    distant.active = false;
                    distant = Main.npc[distantSlot] = new NPC();
                    NativeCompanionNavigationChecks.InitializeTarget(distant, distantSlot, emitterCenter);
                });

                for (int y = 43; y < 48; y++) Main.tile[wallX, y].ClearEverything();
                Require(Collision.CanHitLine(actor.position, actor.width, actor.height, nearby.position, nearby.width, nearby.height),
                    "removing five actual wall tiles exposes the nearby NPC");
                bool shotInDaily = false;
                Func<Projectile, bool> actorArrow = p => p.active && p.owner == actor.whoAmI && p.type == ProjectileID.WoodenArrowFriendly;
                nearby.velocity = new Vector2(8, 0);
                settings.AutoCaptureEnabled = true;
                Require((bool)Call(host,"SetBehavior",profile.Id,settings),"enable capture during the enemy opening");
                actor.inventory[18] = new Item(ItemID.BugNet);
                Terraria.GameContent.TextureAssets.Item[ItemID.BugNet] = NativeTargetMotionInputChecks.CpuTexture(24,24);
                // The same opportunity as the successful passive net test,
                // except the immediate enemy can now reach the companion.
                var bunny = Main.npc[117] = new NPC { whoAmI=117, active=true, life=5, lifeMax=5, friendly=true,
                    type=NPCID.Bunny, width=28, height=28, catchItem=ItemID.Bunny };
                bunny.Center = actor.Center + new Vector2(14,-10);
                bytes = allocated?.Invoke() ?? 0;
                started = Stopwatch.GetTimestamp();
                int attackFrames = 0;
                for (; attackFrames < 160 && nearby.life == nearby.lifeMax; attackFrames++)
                {
                    step();
                    RecordGroup();
                    Require(actor.HeldItem.type != ItemID.BugNet && bunny.active, "actual self-defense never yields to the net");
                    if (Main.projectile.Any(actorArrow))
                        shotInDaily |= actor.CurrentLoadoutIndex == daily && ReferenceEquals(actor.armor[0], dailyArmor);
                }
                milliseconds = (Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency;
                Console.WriteLine($"WORKLOAD AI fishing defense opening: frames={attackFrames} elapsedMS={milliseconds:F3} " +
                    $"allocatedBytes={(allocated == null ? "unavailable" : (allocated() - bytes).ToString())} {Trace()}");
                Require(shotInDaily && nearby.life < nearby.lifeMax && distant.life == distant.lifeMax &&
                    actor.inventory[arrowSlot].stack < ammo && other.CurrentLoadoutIndex == peerLoadout,
                    "opening commits the actor's real bow, daily native armor, arrow debit and nearby NPC hit only: " + Trace());

                bunny.active = false;
                nearby.active = false;
                for (int frame = 0; frame < 320; frame++)
                {
                    step();
                    RecordGroup();
                    if (actor.CurrentLoadoutIndex == fishing && NativeCompanionFishingLineChecks.WetBobber(actor) != null &&
                        (bool)Get(activity, "Hold")) break;
                }
                Require(ReferenceEquals(Get(role, "Fishing"), activity) && (bool)Get(activity, "Hold") &&
                    Vector2.DistanceSquared(actor.Bottom, feet) <= 12 * 12 &&
                    (Vector2)Get(Get(activity, "Water"), "Center") == center && ReferenceEquals(actor.armor[3], fishingAccessory) &&
                    NativeCompanionFishingLineChecks.WetBobber(actor) != null && distant.life == distant.lifeMax &&
                    groups.SequenceEqual(new[] { fishing, daily, fishing }),
                    "ending real danger returns once to the original fishing group and resumes a native line at the same anchor with a distant foe still present: " + Trace());
                Console.WriteLine("PASS AI fishing self-defense: original weapon and damage only after an actual opening, then native armor and line resume. " + Trace());

                ammo = actor.inventory[arrowSlot].stack;
                int beforeSource = distant.life;
                var emitter = Main.projectile[Projectile.NewProjectile(new EntitySource_Parent(distant), distant.Center,
                    new Vector2(-18, 0), ProjectileID.FlamingWood, 8, 0, Main.myPlayer)];
                Require(emitter.active && emitter.hostile, "native factory registers a live projectile with its actual parent NPC");
                bool sourcedAttack = false;
                for (int frame = 0; frame < 120 && distant.life == beforeSource; frame++)
                {
                    step();
                    RecordGroup();
                    if (actor.inventory[arrowSlot].stack < ammo)
                        sourcedAttack |= actor.CurrentLoadoutIndex == daily && ReferenceEquals(actor.armor[0], dailyArmor);
                }
                if (emitter.active) emitter.Kill();
                Require(sourcedAttack && distant.life < beforeSource && groups.SequenceEqual(new[] { fishing, daily, fishing, daily }),
                    "the same otherwise harmless NPC becomes a valid target when its actual native projectile threatens this actor: " + Trace());
                Console.WriteLine("PASS AI fishing actual parent projectile authorizes native retaliation exclusively against its source. " + Trace());
            }
            finally
            {
                Main.npc[nearSlot] = priorNear;
                Main.npc[distantSlot] = priorDistant;
                Main.npc[117] = priorBunny;
                actor.inventory[18] = priorNet;
                Terraria.GameContent.TextureAssets.Item[ItemID.BugNet] = priorTexture;
                Require((bool)Call(host, "SetBehavior", profile.Id, oldSettings), "restore the neighboring stop and death scenarios' settings");
            }
        }
    }
}
