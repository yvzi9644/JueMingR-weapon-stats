using System;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Fishing;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.FishDropRules;
using Terraria.ID;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionFishingNpcChecks
    {
        private const int Slot = 31;
        private const int Far = 670;

        // Keep the two real offline clients and the successor cast from the echo test.
        // The original 120-tile world cannot put an NPC outside team interest.
        internal static void Inland(Player body, Player other, Action run)
        {
            var human = Main.LocalPlayer;
            var tiles = Main.tile;
            var surface = Main.worldSurface;
            var rock = Main.rockLayer;
            var right = Main.rightWorld;
            var bottom = Main.bottomWorld;
            var origin = human.position;
            var first = body.position;
            var second = other.position;
            int spawn = Main.spawnTileX;
            try
            {
                // Native scene scans subtract ocean sand. Move the whole bank
                // inland before either cast, never a live bobber by itself.
                Main.maxTilesX = 1000;
                Main.maxTilesY = 300;
                Main.rightWorld = Main.maxTilesX * 16;
                Main.bottomWorld = Main.maxTilesY * 16;
                Main.worldSurface = 70;
                Main.rockLayer = 130;
                Main.tile = new Tile[Main.maxTilesX, Main.maxTilesY];
                for (int x = 0; x < Main.maxTilesX; x++)
                    for (int y = 0; y < Main.maxTilesY; y++)
                        Main.tile[x,y] = x >= 400 && x < 520 && y < 62 ? tiles[x - 400,y] : new Tile();
                human.position.X += 400 * 16;
                body.position.X += 400 * 16;
                other.position.X += 400 * 16;
                Main.spawnTileX += 400;
                run();
            }
            finally
            {
                Main.tile = tiles;
                Main.maxTilesX = tiles.GetLength(0);
                Main.maxTilesY = tiles.GetLength(1);
                Main.rightWorld = right;
                Main.bottomWorld = bottom;
                Main.worldSurface = surface;
                Main.rockLayer = rock;
                Main.spawnTileX = spawn;
                human.position = origin;
                body.position = first;
                other.position = second;
            }
        }

        internal static void Run(object host, Player body, Player other, Projectile shot, Action step, Action<byte[]> receive)
        {
            var human = Main.LocalPlayer;
            var actor = Call(host, "Owned", body);
            var primary = Main.npc;
            var prior = (NPC[])primary.Clone();
            var rod = human.inventory[0];
            var bait = human.inventory[54];
            var position = other.position;
            var quest = Main.anglerQuest;
            var finishedToday = Main.anglerQuestFinished;
            var random = Main.rand;
            var context = AccessTools.Field(typeof(Projectile), "_context");
            var previous = context.GetValue(null);
            var draw = new FishingContext();
            try
            {
                Main.anglerQuestFinished = false;
                human.inventory[0] = new Item(ItemID.WoodFishingPole);
                human.inventory[54] = new Item(ItemID.Worm);
                context.SetValue(null, draw);
                // Wetness precedes the waterline. AI_061 admits a draw only
                // once the actual vertical velocity settles within 0.01.
                for (int i = 0; i < 60; i++)
                {
                    step();
                    if (shot.wet && Math.Abs(shot.velocity.Y) <= .01f) break;
                }
                Require(shot.active && shot.wet && shot.ai[0] == 0 && Math.Abs(shot.velocity.Y) <= .01f &&
                    shot.owner == body.whoAmI && Call(host, "ProjectileActor", shot) == actor,
                    "settled successor with retained actor lease at the network pond: " + shot.velocity);

                void Quest(int type, bool finished = false)
                {
                    Main.anglerQuest = Array.IndexOf(Main.anglerQuestItemNetIDs, type);
                    receive(new byte[] {5, 0, 74, (byte)Main.anglerQuest, (byte)(finished ? 1 : 0)});
                    var line = Get(actor, "FishingLine");
                    Require((int)Get(line, "Quest") == Main.anglerQuest && (bool)Get(line, "QuestFinished") == finished,
                        "actor-specific quest delivered by 74");
                }
                void Check(string label, bool local, bool eligible, bool player = false)
                {
                    int fish = Main.anglerQuestItemNetIDs[Main.anglerQuest];
                    bool present = NPC.AnyNPCs(NPCID.Angler);
                    var table = Call(host, "EnterNpcObservation");
                    try
                    {
                        Require(table == primary && Main.npc != primary && (NPC.FindFirstNPC(NPCID.Angler) >= 0) == local,
                            label + " actual interest table membership");
                    }
                    finally { Call(host, "LeaveNpcObservation", table); }
                    var owner = player ? human : body;
                    var b = shot;
                    if (player)
                    {
                        b = new Projectile();
                        b.SetDefaults(shot.type);
                        b.owner = human.whoAmI;
                        b.whoAmI = Main.maxProjectiles - 1;
                        b.active = b.wet = true;
                        b.Center = shot.Center;
                        b.velocity = shot.velocity;
                        Require(Call(host, "ProjectileActor", b) == null, "human control has no actor lease");
                    }
                    Main.rand = new UnifiedRandom(20261221);
                    draw.Random = new UnifiedRandom(121);
                    int ordinary = 0, qualified = 0;
                    bool caught = false;
                    for (int i = 0; i < 128; i++)
                    {
                        // Skip only the random wait between draws. Vanilla AI must build
                        // the attempt, roll the item and leave its own bite for the reel.
                        b.ai[1] = b.localAI[2] = 0;
                        b.localAI[1] = 661;
                        draw.Player = null;
                        b.AI();
                        if (draw.Player != owner || Main.npc != primary || Main.LocalPlayer != human)
                            Require(false, $"{label} attempt={i} actor={draw.Player?.whoAmI} owner={owner.whoAmI} " +
                                $"velocity={b.velocity} wet={b.wet} ai={b.ai[0]} wait={b.localAI[1]} primary={Main.npc == primary} human={Main.LocalPlayer == human}");
                        if (draw.Fisher.questFish == fish) qualified++;
                        if (b.ai[1] >= 0 || b.localAI[1] <= 0) continue;
                        if (b.localAI[1] == fish) { caught = true; break; }
                        ordinary++;
                        if (!eligible || qualified == 0) break;
                    }
                    Require((qualified > 0) == eligible && caught == eligible && (caught || ordinary > 0),
                        $"{label} fish={fish} primary={present} local={local} eligible={qualified} ordinary={ordinary} bite={caught}");
                }
                void Biome(ushort tile, int fish)
                {
                    for (int x = 405; x < 505; x++)
                        for (int y = 62; y < 86; y++)
                            NativeToolsChecks.Tile(x, y, tile);
                    AccessTools.Method(host.GetType(), "InvalidateActorEnvironment").Invoke(null, new[] {actor});
                    Require((bool)Call(host, "RefreshActorEnvironment", actor) &&
                        body.ZoneJungle == (tile == TileID.JungleGrass) && body.ZoneDesert == (tile == TileID.Sand),
                        "native actor biome for " + fish);
                    Quest(fish);
                }
                Biome(TileID.Stone, ItemID.Slimefish);
                Check("absent", false, false);
                // A retired observation cannot be reseeded by an arbitrary
                // same-slot 23. Use a new Angler for the first-entry control.
                SendNpc(NPCID.Angler, 1, 466, Slot - 1);
                Check("near", true, true);
                SendNpc(NPCID.Angler, 1, Far, Slot - 1);
                Require(NPC.AnyNPCs(NPCID.Angler), "primary retained distant Angler");
                Check("human far", false, true, player: true);
                Check("actor far", false, true);
                CombatNetworkFixture.Npc(Slot - 1, 1, NPCID.Angler, false);
                SendNpc(NPCID.Angler, 1, Far);
                other.Center = primary[Slot].Center;
                SendNpc(NPCID.Angler, 1, Far);
                Check("another actor near", true, true);
                WithoutPrimary(() => Check("observed only", true, false));
                other.position = position;
                NativeQuickItemChecks.BeginWorldStep();
                Call(host, "AdvanceNpcObservation");
                Check("after interest exit", false, true);
                Quest(ItemID.Slimefish, finished: true);
                Check("already submitted", false, false);
                Quest(ItemID.Slimefish);
                var stock = body.inventory[2];
                try
                {
                    body.inventory[2] = new Item(ItemID.Slimefish);
                    Check("already held", false, false);
                }
                finally { body.inventory[2] = stock; }
                CombatNetworkFixture.Npc(Slot, 1, NPCID.Angler, false);
                Require(!NPC.AnyNPCs(NPCID.Angler), "primary processed inactive Angler");
                Check("death", false, false);
                SendNpc(NPCID.Guide, 2, Far);
                Check("same slot, different NPC", false, false);
                SendNpc(NPCID.Angler, 3, Far);
                Biome(TileID.Sand, ItemID.ScarabFish);
                Check("desert", false, true);
                Biome(TileID.JungleGrass, ItemID.Catfish);
                var preview = Call(host, "CompanionFishingCandidates", ((CompanionProfile)Get(actor, "Profile")).Id);
                Require((bool)Get(preview, "Known") && ((FishKey[])Get(preview, "Keys")).Contains(new FishKey(FishKind.Item, ItemID.Catfish)),
                    "actor preview includes distant Jungle quest");
                Check("jungle", false, true);
                for (int i = 0; i < 220 && !body.HasItem(ItemID.Catfish); i++) step();
                Require(!shot.active && body.inventory.Where(i => i.type == ItemID.Catfish).Sum(i => i.stack) == 1 &&
                    !human.HasItem(ItemID.Catfish) && !other.HasItem(ItemID.Catfish), "real Jungle quest reel pays the fishing actor once");
                VerifySummons(host, body);
                Console.WriteLine("PASS AI world NPCs: near/far/retired, human control, real 74/23, wet quest rolls, Jungle payout and summon checks.");
            }
            finally
            {
                context.SetValue(null, previous);
                Main.rand = random;
                Main.anglerQuest = quest;
                Main.anglerQuestFinished = finishedToday;
                prior.CopyTo(primary, 0);
                human.inventory[0] = rod;
                human.inventory[54] = bait;
                other.position = position;
                Call(host, "ClearWorldSources");
            }
        }

        private static void SendNpc(int type, byte generation, int x, int slot = Slot)
        {
            var old = Main.npc[slot];
            byte[] frame;
            try
            {
                var npc = (NPC)AccessTools.Method(typeof(NPC), "NewNPCInstanceInSlot").Invoke(null, new object[] { slot, generation });
                npc.SetDefaults(type);
                npc.whoAmI = slot;
                npc.active = true;
                npc.life = npc.lifeMax;
                npc.position = new Vector2(x * 16, 680);
                npc.spawnNeedsSyncing = false;
                frame = CombatNetworkFixture.Serialize(23, slot);
            }
            finally { Main.npc[slot] = old; }
            CombatNetworkFixture.Receive(frame);
        }

        // Keep the actual decoded 23 on the team and model only the difference
        // in receiver timing. This does not simulate transport ordering.
        private static void WithoutPrimary(Action test, int slot = Slot, int priorType = 0)
        {
            var primary = Main.npc;
            var old = primary[slot];
            var occupant = new NPC { whoAmI = slot };
            if (priorType != 0)
            {
                occupant.SetDefaults(priorType);
                Set(occupant, "generation", (byte)(old.generation - 1));
                occupant.active = true;
                occupant.life = occupant.lifeMax;
                occupant.position = new Vector2(Far * 16, 680);
            }
            primary[slot] = occupant;
            try { test(); }
            finally { primary[slot] = old; }
        }

        private static void VerifySummons(object host, Player body)
        {
            var primary = Main.npc;
            var eye = new Item(ItemID.SuspiciousLookingEye);
            int slot = Slot + 1;
            void Observe(Action test, bool nearby = false)
            {
                var table = Call(host, "EnterNpcObservation");
                try
                {
                    var local = Main.npc;
                    Require(local != primary && local[slot].active == nearby, "actual actor NPC membership");
                    test();
                    Require(Main.npc == local && local[slot].active == nearby, "predicate leaves local targeting unchanged");
                }
                finally { Call(host, "LeaveNpcObservation", table); }
                Require(Main.npc == primary, "human NPC table restored");
            }
            void Check(int type, bool nearby = false, int priorType = 0)
            {
                Observe(() =>
                {
                    bool activeEye = type == NPCID.EyeofCthulhu || priorType == NPCID.EyeofCthulhu;
                    bool activeDuke = type == NPCID.DukeFishron || priorType == NPCID.DukeFishron;
                    Require((bool)Call(host, "DukePresent") == activeDuke &&
                        (bool)Call(host, "RealEventOngoing", (int)ItemID.SuspiciousLookingEye) == activeEye &&
                        NPC.AnyNPCs(NPCID.DukeFishron) == activeDuke &&
                        NPC.AnyDanger() == (type != 0) && (bool)Call(body, "ItemCheck_CanUse", eye, false) != activeEye &&
                        NPC.FindFirstNPC(NPCID.EyeofCthulhu) == (nearby && type == NPCID.EyeofCthulhu ? slot : -1),
                        $"night summon gate and local target isolation: type={type} nearby={nearby} prior={priorType}");
                }, nearby);
            }
            void SideFirst(int type, int otherBoss)
            {
                foreach (int prior in new[] { 0, NPCID.BlueSlime, otherBoss })
                    WithoutPrimary(() => Check(type, true, prior), slot, prior);
            }
            bool day = Main.dayTime;
            try
            {
                Main.dayTime = false;
                SendNpc(NPCID.DukeFishron, 4, 466, slot);
                SideFirst(NPCID.DukeFishron, NPCID.EyeofCthulhu);
                SendNpc(NPCID.DukeFishron, 4, Far, slot);
                Check(NPCID.DukeFishron);
                CombatNetworkFixture.Npc(slot, 4, NPCID.DukeFishron, false);
                slot++;
                SendNpc(NPCID.EyeofCthulhu, 5, 466, slot);
                SideFirst(NPCID.EyeofCthulhu, NPCID.DukeFishron);
                SendNpc(NPCID.EyeofCthulhu, 5, Far, slot);
                Check(NPCID.EyeofCthulhu);
                bool Hinders(Player player) => (bool)Call(player, "AnyBossHindersRespawnTime");
                var boss = primary[slot];
                boss.Center = body.Center + new Vector2(3999, 0);
                Observe(() => Require(Hinders(body), "respawn range extends beyond team interest"));
                boss.Center = body.Center + new Vector2(4100, 0);
                boss.interactedWithPlayerLocally = true;
                Observe(() => Require(!Hinders(body), "human hit history cannot extend actor respawn"));
                Require(Hinders(Main.LocalPlayer), "human retains local boss history");
                CombatNetworkFixture.Npc(slot, 5, NPCID.EyeofCthulhu, false);
                Check(0);
            }
            finally { Main.dayTime = day; }
            slot++;
            SendNpc(NPCID.CultistTablet, 6, 466, slot);
            WithoutPrimary(() => Observe(() => Require(NPC.AnyoneNearCultists() &&
                NPC.FindFirstNPC(NPCID.CultistTablet) == slot, "nearby tablet veto survives an unrelated distant primary slot"),
                nearby: true), slot, NPCID.BlueSlime);
            SendNpc(NPCID.CultistTablet, 6, Far, slot);
            primary[slot].Center = body.Center + new Vector2(2350, 0);
            Observe(() => Require(NPC.AnyoneNearCultists() && NPC.FindFirstNPC(NPCID.CultistTablet) == -1,
                "cultist predicate uses one table for both slot and position"));
            SendNpc(NPCID.Guide, 7, Far, slot);
            var guide = primary[slot];
            guide.homeless = false;
            guide.homeTileX = Far;
            guide.homeTileY = 42;
            Observe(() => Require(TeleportPylonsSystem.DoesPositionHaveEnoughNPCs(1, new Point16(Far, 42)),
                "remote pylon counts an actual housed resident"));
            // The per-owner cap is reached before world capacity in this three-player session.
            for (int i = 0; i < 70; i++)
                primary[i] = new NPC { active = true, whoAmI = i, releaseOwner = (short)body.whoAmI };
            Observe(() => Require(!NPC.CanReleaseNPCs(body.whoAmI) && NPC.CanReleaseNPCs(Main.myPlayer),
                "release quota counts distant NPCs for their own releaser"));
        }
    }
}
