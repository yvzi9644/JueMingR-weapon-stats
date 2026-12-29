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
        private static void FallSafetyRegression(object context, object host, object profiles, Player human, bool standalone)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo failure = null;
            void Check(Action<object, object, Player> check)
            {
                try { check(host, profiles, human); }
                catch (JueMingR.Testing.BusinessAssertionException error)
                {
                    Console.WriteLine($"NAV descent failure: {check.Method.Name} {error}");
                    if (failure == null) failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);
                }
            }
            if (standalone)
            {
                Check(ChangedFallEquipment);
                Check(ChangedShaftLiquid);
                Check(TolerableFalls);
                Check((h, p, owner) => NativeMovingFall(context, h, p, owner));
                Check(ReplanDuringDrop);
            }
            Check(StackedLanding);
            Check(ChangingGravityShaft);
            Check(MovingEdge);
            Check(UnreachableRescue);
            Check(EscapeAboveShaft);
            Check(TallShafts);
            Check(LimitedLavaTime);
            failure?.Throw();
            Console.WriteLine("PASS native descent safety and survivable injury.");
        }

        private static void TallShafts(object host, object profiles, Player human)
        {
            const int top = 80, middle = 111, floor = 142;
            var tiles = Main.tile;
            int height = Main.maxTilesY;
            float bottom = Main.bottomWorld;
            void Shaft(int end)
            {
                Main.maxTilesY = 220;
                Main.bottomWorld = Main.maxTilesY * 16;
                Main.tile = new Tile[Width, Main.maxTilesY];
                for (int x = 0; x < Width; x++)
                    for (int y = 0; y < Main.maxTilesY; y++) Main.tile[x, y] = new Tile();
                FallShaft(top, end);
                if (end == floor) Fill(48, 84, middle, TileID.Platforms);
            }
            try
            {
                using (var run = new Scenario(host, profiles, human, "drop-twice", RoomX(60), top, () => Shaft(floor)))
                {
                    var body = run.Body;
                    body.statLife = 85;
                    body.AddBuff(BuffID.Bleeding, 600);
                    body.inventory[33] = new Item(ItemID.LesserHealingPotion);
                    human.Bottom = new Vector2(RoomX(60), middle * 16);
                    int contact = -1, hurt = -1;
                    for (int i = 0; i < 210; i++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (contact < 0 && body.Bottom.Y >= middle * 16 - .01f)
                        {
                            contact = i;
                            Require(body.statLife == 85, "native first contact precedes the 60 HP debit");
                            human.Bottom = new Vector2(RoomX(60), floor * 16);
                        }
                        if (hurt < 0 && body.statLife == 25) hurt = i;
                        if (contact >= 0) Require(!body.controlDown && !body.dead && body.Bottom.Y <= middle * 16 + .1f,
                            "the second 31-tile fall cannot spend the 85 HP observed before native Hurt");
                    }
                    Require(contact > 0 && hurt > contact && body.statLife == 25 && OnFloor(body, middle),
                        "the middle platform receives exactly one pending fall and keeps the actor safe");
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    Require((bool)Call(host, "UseItemOnce", profile.Id, CompanionInventoryArea.Inventory, 33),
                        "real potion accepted between two falls");
                    for (int i = 0; i < 180 && body.statLife != 15; i++) run.StepOwner(Vector2.Zero);
                    Console.WriteLine($"NAV double drop contact={contact} hurt={hurt} end={body.Bottom} life={body.statLife}");
                    Require(body.statLife == 15 && !body.dead && OnFloor(body, floor),
                        "the second descent resumes after actual healing and subtracts 60 from 75");
                }
                using (var run = new Scenario(host, profiles, human, "drop-eighty", RoomX(60), top,
                    () => Shaft(top + 80), ItemID.LuckyHorseshoe))
                {
                    var counter = NavigationType(host.GetType().Assembly, "CompanionFallSafety").GetProperty("ContinuationSteps", ReflectionMembers);
                    Require(counter != null, "long descent continuation has a debug work counter");
                    human.Bottom = new Vector2(RoomX(60), (top + 80) * 16);
                    long peak = 0;
                    for (int i = 0; i < 240 && !OnFloor(run.Body, top + 80); i++)
                    {
                        long before = (long)counter.GetValue(null);
                        run.StepOwner(Vector2.Zero);
                        peak = Math.Max(peak, (long)counter.GetValue(null) - before);
                    }
                    Console.WriteLine($"NAV 80 tiles feet={run.Body.Bottom} peakExtraSteps={peak}");
                    Require(OnFloor(run.Body, top + 80) && !run.Body.dead && peak > 0 && peak <= 3 * 120,
                        "a horseshoe covers the clear 80-tile shaft, with finite continuation work");
                }
            }
            finally { Main.maxTilesY = height; Main.bottomWorld = bottom; Main.tile = tiles; }
        }

        private static void LimitedLavaTime(object host, object profiles, Player human)
        {
            using (var run = new Scenario(host, profiles, human, "drop-lava-limit", RoomX(60), 80,
                () => FallShaft(80, 86), ItemID.LavaCharm))
            {
                var body = run.Body;
                for (int i = 0; i < 40; i++) run.StepOwner(Vector2.Zero);
                Require(!body.lavaImmune && body.lavaTime > 24, "the charm supplies finite protection only");
                for (int x = 48; x <= 84; x++)
                    for (int y = 83; y < 86; y++)
                    {
                        Main.tile[x, y].liquid = 255;
                        Main.tile[x, y].lava(true);
                    }
                human.Bottom = new Vector2(RoomX(60), 86 * 16);
                for (int i = 0; i < 36; i++)
                {
                    run.StepOwner(Vector2.Zero);
                    Require(!body.controlDown && OnFloor(body, 80), "a finite charm cannot promise a safe submerged landing");
                }
                body.AddBuff(BuffID.ObsidianSkin, 600);
                for (int i = 0; i < 100 && !body.lavaWet; i++) run.StepOwner(Vector2.Zero);
                Require(body.lavaImmune && body.lavaWet && !body.dead, "real immunity allows lava entry");
            }
        }

        private static void ChangingGravityShaft(object host, object profiles, Player human)
        {
            const int upper = 60, lower = 115;
            double surface = Main.worldSurface;
            try
            {
                Main.worldSurface = 50;
                using (var run = new Scenario(host, profiles, human, "drop-gravity", RoomX(60), upper,
                    () => FallShaft(upper, lower)))
                {
                    Require(run.Body.gravity < Player.defaultGravity * .8f, "the upper platform starts in low gravity");
                    human.Bottom = new Vector2(RoomX(60), lower * 16);
                    for (int tick = 0; tick < 120; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        Require(!run.Body.controlDown && run.Body.Bottom.Y <= upper * 16 + 1 && !run.Body.dead,
                            "the long harmful remainder below the reset band prevents departure");
                    }
                }
            }
            finally { Main.worldSurface = surface; }
        }

        private static void MovingEdge(object host, object profiles, Player human)
        {
            const int upper = 74, lower = 115, edge = 65 * 16;
            using (var run = new Scenario(host, profiles, human, "fall-edge", edge + 7, upper, () =>
            {
                Fill(32, 64, upper, TileID.Stone);
                Fill(65, 65, upper + 6, TileID.Stone);
                Fill(25, 130, lower, TileID.Stone);
            }))
            {
                // Begin with real run-speed momentum. A vertical ray sees the
                // one-tile shelf, but coasting and holding right both miss it.
                run.Body.velocity.X = 2.8f;
                human.Bottom = new Vector2(RoomX(79), lower * 16);
                for (int tick = 0; tick < 105; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    Require(!run.Body.dead && run.Body.Bottom.Y <= (upper + 6) * 16 + 1,
                        "the selected trajectory stays above the shaft or actually lands on its narrow shelf");
                }
            }
        }

        private static void StackedLanding(object host, object profiles, Player human)
        {
            const int upper = 74, middle = 80, deep = 115;
            using (var run = new Scenario(host, profiles, human, "drop-middle", RoomX(60), upper, () =>
            {
                Fill(32, 102, upper, TileID.Platforms);
                Fill(32, 102, middle, TileID.Platforms);
                Fill(32, 102, deep, TileID.Stone);
            }))
            {
                human.Bottom = new Vector2(RoomX(60), middle * 16);
                var selector = NavigationType(host.GetType().Assembly, "CompanionStepSelector");
                var steps = selector.GetProperty("StepsThisTick", ReflectionMembers);
                Require(steps != null, "native descent checks need the production forecast counter");
                int down = -1, release = -1, stable = 0, peak = 0;
                for (int tick = 0; tick < 150 && stable < 16; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    var body = run.Body;
                    peak = Math.Max(peak, (int)steps.GetValue(null));
                    if (down < 0 && body.controlDown) down = tick;
                    if (down >= 0 && release < 0 && !body.controlDown && body.velocity.Y > 0) release = tick;
                    stable = OnFloor(body, middle) ? stable + 1 : 0;
                    Require(!body.dead && body.Bottom.Y <= middle * 16 + 1,
                        "native Down ends before the intermediate support above the lethal floor");
                }
                Console.WriteLine($"NAV stack down={down} release={release} stable={stable} peakSteps={peak}");
                Require(down >= 0 && release > down && stable == 16 && peak > 0 && peak <= 1200,
                    "the ordinary actor releases and settles on the second platform within bounded forecast work");
            }
        }

        private static void UnreachableRescue(object host, object profiles, Player human)
        {
            const int upper = 74, lower = 115;
            using (var run = new Scenario(host, profiles, human, "drop-no-anchor", RoomX(60), upper,
                () => FallShaft(upper, lower)))
            {
                var body = run.Body;
                var item = new Item(ItemID.GrapplingHook);
                var previous = body.miscEquips[4];
                bool flag = Main.projHook[item.shoot];
                try
                {
                    Main.projHook[item.shoot] = ContentSamples.ProjectilesByType[item.shoot].aiStyle == 7;
                    body.miscEquips[4] = item;
                    for (int i = 0; i < 16; i++) run.StepOwner(Vector2.Zero);
                    Require((float)Get(Get(Get(run.Actor, "Mobility"), "Observed"), "HookRange") > 0 &&
                        !body.noFallDmg && !body.hasWings, "native hook observed without fall immunity");
                    human.Bottom = new Vector2(RoomX(60), lower * 16);
                    for (int tick = 0; tick < 120; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        Require(!body.controlDown && !body.dead && body.Bottom.Y <= upper * 16 + 1,
                            "a hook with no intervening anchor cannot authorize a lethal planned exit");
                    }
                }
                finally { body.miscEquips[4] = previous; Main.projHook[item.shoot] = flag; }
            }
        }

        private static void EscapeAboveShaft(object host, object profiles, Player human)
        {
            const int upper = 74, lower = 115, edge = 65 * 16;
            using (var run = new Scenario(host, profiles, human, "escape-pit", edge + 9, upper, () =>
            {
                Fill(32, 64, upper, TileID.Stone);
                Fill(32, 118, lower, TileID.Stone);
            }))
            {
                int slot = Array.FindIndex(Main.npc, npc => npc == null || !npc.active);
                Require(slot >= 0, "pit escape needs an unused threat slot");
                NPC original = Main.npc[slot];
                try
                {
                    var enemy = new NPC();
                    enemy.SetDefaults(NPCID.Harpy);
                    enemy.active = true;
                    enemy.position = new Vector2(run.Body.Left.X - enemy.width - 3, upper * 16 - 40);
                    Main.npc[slot] = enemy;
                    int threats = 0;
                    for (int tick = 0; tick < 18; tick++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if ((bool)Get(Navigator(run.Actor), "TemporaryControl")) threats++;
                        Require(!run.Body.dead && run.Body.Bottom.Y <= upper * 16 + 1,
                            "a rejected emergency jump must not fall back to a lethal horizontal input");
                    }
                    Require(threats > 0, "real emergency arbitration reached the edge guard");
                }
                finally { Main.npc[slot] = original; }
            }
        }
    }
}
