using System;
using JueMingR.Platform.Companions;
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
        private static void FishingStandRegression(object context, object host, object profiles, Player human)
        {
            var current = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var before = current.GetValue(null);
            var seats = Main.sittingManager;
            var drops = Main.FishDropsDB;
            var chum = Main.instance.ChumBucketProjectileHelper;
            try
            {
                Main.sittingManager = new AnchoredEntitiesCollection();
                Main.FishDropsDB = new FishDropRuleList();
                new GameContentFishDropPopulator(Main.FishDropsDB).Populate();
                Main.instance.ChumBucketProjectileHelper = new ChumBucketProjectileHelper();
                foreach (string scene in new[] { "open", "closed", "hover", "deck", "edge", "lip", "zone", "air", "slope" })
                    FishingBank(context, host, profiles, human, scene);
            }
            finally
            {
                if (human.mount.Active) human.mount.Dismount(human);
                Main.sittingManager = seats;
                Main.FishDropsDB = drops;
                Main.instance.ChumBucketProjectileHelper = chum;
                current.SetValue(null, before);
            }
        }

        private static void FishingBank(object context, object host, object profiles, Player human, string scene)
        {
            const int floor = 80, door = 80, target = 90;
            bool doorway = scene == "closed" || scene == "open";
            bool deck = scene == "deck" || scene == "edge";
            bool lip = scene == "lip";
            bool hover = scene == "hover" || deck || lip;
            bool restricted = scene == "zone", airborne = scene == "air";
            var goal = new Vector2(RoomX(target), floor * 16);
            var start = hover ? goal : new Vector2(RoomX(71), floor * 16);
            int left = deck ? target - 3 : target + 4;
            var pool = new Rectangle(left * 16, (floor + 3) * 16, (target + 15 - left) * 16, 21 * 16);
            PublishZone(host, target, floor - 3, target, floor - 1, restricted ? "Move" : "None");
            using (var run = new NativeFollowWorld(context, host, profiles, human, "bank-" + scene, start, start, () =>
            {
                if (scene == "slope")
                {
                    PlaceFixtureStrip(43, target - 1, floor, TileID.Stone);
                    PlaceFixtureStrip(target, target + 2, floor + 1, TileID.Stone);
                    PlaceFixtureSlope(target, floor, 1);
                }
                else PlaceFixtureStrip(43, scene == "edge" || lip ? target : target + 2, floor, deck ? TileID.Platforms : TileID.Stone);
                if (doorway)
                {
                    PlaceFixtureStrip(43, target + 1, floor - 4, TileID.Stone);
                    for (int i = 0; i < 3; i++) BroomDoorTile(door, floor - 3 + i, TileID.ClosedDoor, i * 18);
                    if (scene == "open") Require(WorldGen.OpenDoor(door, floor - 2, 1), "pre-open native control door");
                }
                for (int i = left; i < target + 15; i++)
                    for (int j = floor + 3; j < floor + 24; j++) Main.tile[i, j].liquid = 255;
            }))
            {
                var body = run.Body;
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                body.inventory[0] = new Item(ItemID.WoodFishingPole);
                body.inventory[55] = new Item(ItemID.Worm) { stack = 30 };
                for (int i = 0; i < 8; i++) run.Step();
                Require(body.Bottom == start && OnFloor(body, floor), "ready on the bank");
                human.Bottom = goal;
                if (hover)
                {
                    body.miscEquips[3] = new Item(ItemID.WitchBroom);
                    body.mount.SetMount(MountID.WitchBroom, body);
                    human.mount.SetMount(MountID.WitchBroom, human);
                    body.Bottom = human.Bottom = goal - new Vector2(0, deck || lip ? 96 : 144);
                    if (lip) body.position.X += 20;
                    for (int i = 0; i < 45; i++) run.Step();
                    human.mount.Dismount(human);
                    for (int i = 0; i < 120 && !OnFloor(human, floor); i++) run.Step();
                    Require(OnFloor(human, floor) && body.mount.Active && body.Bottom.Y < goal.Y - 16,
                        "owner lands while follower is still riding above the bank");
                    if (scene == "edge") body.position.X += 20;
                }
                if (scene == "slope")
                {
                    human.Bottom = goal + new Vector2(7, 0);
                    for (int i = 0; i < 12; i++) run.Step();
                    Require(human.Bottom.Y > goal.Y && human.Bottom.Y < goal.Y + 16 && Math.Abs(human.velocity.Y) < .1f,
                        "owner rests on a native slope: " + human.Bottom);
                }
                if (airborne)
                {
                    human.mount.SetMount(MountID.WitchBroom, human);
                    human.Bottom = goal - new Vector2(0, 96);
                }
                var request = human.Bottom;
                Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true), "ordinary fishing command");
                if (airborne) human.mount.Dismount(human);
                human.Bottom = start;
                void Step()
                {
                    Main.sittingManager.ClearPlayerAnchors();
                    NativeQuickItemChecks.BeginWorldStep();
                    Call(host, "Update", (ulong)Main.GameUpdateCount);
                    NativeCompanionFishingLineChecks.UpdateActorsAndProjectiles(body);
                    Require(!body.dead && !(bool)Get(run.Actor, "Faulted"), "native fishing failure: " + GetOptional(run.Actor, "TerminalFailure"));
                }
                if (airborne)
                {
                    // Leave a hole in the required footprint before the air
                    // can be confirmed. No warning may precede that evidence.
                    var cell = Main.tile[target, floor - 6];
                    Main.tile[target, floor - 6] = null;
                    for (int i = 0; i < 45; i++)
                    {
                        Step();
                        Require(string.IsNullOrEmpty(body.chatOverhead.chatText) && body.Bottom == start,
                            "missing bank terrain must wait without a false air message");
                    }
                    Main.tile[target, floor - 6] = cell;
                }
                if (restricted || airborne)
                {
                    string expected = restricted ? "无法前往禁区中的钓位" : "无法前往空中的钓位";
                    int notices = 0;
                    for (int i = 0; i < 600; i++)
                    {
                        // Clear the previous overhead display, so a repeated
                        // native chat message counts again on the next tick.
                        body.chatOverhead.chatText = "";
                        Step();
                        if (body.chatOverhead.chatText == expected) notices++;
                        Require(string.IsNullOrEmpty(body.chatOverhead.chatText) || body.chatOverhead.chatText == expected,
                            "unexpected fishing message " + body.chatOverhead.chatText);
                        Require(body.Bottom == start && NativeCompanionFishingLineChecks.OwnedBobber(body) == null,
                            "do not chase an invalid request or fish at an alternative bank: " + body.Bottom);
                    }
                    Require(notices == 1, $"expected one actor message {expected}, got {notices}");
                    Console.WriteLine($"NAV fishing {scene} chat={expected} notices={notices}");
                    if (restricted) PublishZone(host, 0, 0, 0, 0, "None");
                    else PlaceFixtureStrip(71, target + 2, floor - 6, TileID.Platforms);
                }
                bool opened = false, crossed = false, closed = false;
                Projectile wet = null;
                for (int i = 0; i < 600 && wet == null; i++)
                {
                    Step();
                    if (doorway)
                    {
                        opened |= Main.tile[door, floor - 2].type == TileID.OpenDoor;
                        crossed |= opened && body.Left.X >= (door + 1) * 16;
                        closed |= crossed && Main.tile[door, floor - 2].type == TileID.ClosedDoor;
                    }
                    // At the stone lip the entire broom is over open water,
                    // not over the receiving floor of the three landing cases.
                    Require(!hover || lip || body.Bottom.Y <= goal.Y + .1f, "hover crossed the receiving floor: " + body.Bottom);
                    wet = NativeCompanionFishingLineChecks.WetBobber(body);
                }
                Require(!doorway || crossed && (scene == "open" || closed), $"door passage {scene} open={opened} crossed={crossed} closed={closed}");
                Require(wet != null && wet.Hitbox.Intersects(pool) && Math.Abs(body.Bottom.X - request.X) <= (lip ? 20f : 14f) &&
                    Math.Abs(body.Bottom.Y - request.Y) <= (scene == "slope" ? 16f : lip ? 8f : 1f),
                    $"fishing {scene} must reach original bank {request} and cast, feet={body.Bottom} wet={wet?.Hitbox} chat={body.chatOverhead.chatText}");
                if (lip)
                {
                    Vector2 held = body.Bottom;
                    Require(body.mount.Active && body.Left.X > (target + 1) * 16 && held.X == request.X + 20f,
                        "the real hover, not a replacement stand or dismount, must own the wet cast");
                    var activity = Get(run.Actor, "Fishing");
                    for (int i = 0; i < 90; i++)
                    {
                        Step();
                        Require((bool)Get(activity, "Hold") && Vector2.DistanceSquared(body.Bottom, held) < 1f &&
                            NativeCompanionFishingLineChecks.WetBobber(body) != null &&
                            body.mount.Active && !body.controlDown && !body.controlUp && !body.controlLeft && !body.controlRight &&
                            (Vector2)Get(activity, "RequestedFeet") == request, "the hover must stay put while fishing");
                    }
                    // A short alternative can never extend the frozen bank.
                    Set(activity, "FeetGoal", request + new Vector2(20, 0));
                    body.position.X += 18;
                    Call(host, "PrepareFishingLocation", run.Actor);
                    Require(!(bool)Get(activity, "Hold"), "do not stack fallback and hover tolerances");
                    body.Bottom = held;
                    Set(activity, "FeetGoal", request);
                    body.velocity.X = 2;
                    Call(host, "PrepareFishingLocation", run.Actor);
                    Require(!(bool)Get(activity, "Hold"), "moving across the bank is not a settled hover");
                    body.velocity.X = 0;
                    PublishZone(host, target, floor - 2, target, floor - 1, "Move");
                    Call(host, "PrepareFishingLocation", run.Actor);
                    Require(!(bool)Get(activity, "Hold") && (bool)Get(activity, "WaitingForStand"),
                        "an open hover must not override a newly restricted bank");
                }
                Console.WriteLine($"NAV fishing {scene} requested={request} feet={body.Bottom} wet={wet.Hitbox} closed={closed}");
            }
        }
    }
}
