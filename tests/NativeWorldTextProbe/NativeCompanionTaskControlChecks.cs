using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ObjectData;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionTaskControlChecks
    {
        internal static void Run(object context)
        {
            NativeCompanionGoalSemanticsChecks.PrepareWorld();
            NativeBlueprintWorldMatchChecks.InitializeMetadata();
            const int width = 384, height = 160, floor = 73, start = 150;
            const int chestX = 173, bedLeft = 184, standX = 207;
            Main.maxTilesX = width;
            Main.maxTilesY = height;
            Main.rightWorld = width * 16;
            Main.bottomWorld = height * 16;
            Main.Map = new Terraria.Map.WorldMap(width, height);
            Main.worldName = "isolated companion work control";
            typeof(WorldGen).GetField("lastMaxTilesY", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, height);
            var host = Get(context, "Companions");
            var archive = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(archive, "Ready"); });
            Player owner = Main.LocalPlayer;
            int chestIndex = Array.FindIndex(Main.chest, entry => entry == null);
            try
            {
                using (var scene = new NativeCompanionVerticalFollowChecks.Scenario(host, archive, owner,
                    "远程作业跟随", start * 16 + 8, floor, Terrain, tileColumns: width))
                {
                    object actor = scene.Actor;
                    Player body = scene.Body;
                    var profile = (CompanionProfile)Get(actor, "Profile");
                    var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                        (long)Get(actor, "Generation"), profile.DataEpoch);
                    object Anchor() => host.GetType().GetMethod("CaptureFishingAnchor", BindingFlags.Static | BindingFlags.NonPublic)
                        .Invoke(null, new object[] { owner });
                    Dictionary<string, object> Args(params (string Key, object Value)[] args) =>
                        args.ToDictionary(pair => pair.Key, pair => pair.Value);
                    CompanionTaskOutcome Query(string operation, object anchor, params (string Key, object Value)[] args) =>
                        (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", identity, operation, Args(args), anchor);
                    string TileReference(int x, int y, int type)
                    {
                        // Query the actual tile through an inspection anchor.
                        // Only the owner view is sampled here. The worker's
                        // body is driven solely by the native update below.
                        var feet = owner.Bottom;
                        object anchor;
                        try { owner.Bottom = new Vector2(x * 16 + 8, y * 16); anchor = Anchor(); }
                        finally { owner.Bottom = feet; }
                        var result = Query("observe_tiles", anchor, ("around", "here"), ("radius", 2), ("tile_type", type));
                        string pattern = @"\(" + x + "," + y + @"\) [^；]+ · ([a-f0-9]{32})";
                        var reference = Regex.Match(result.Detail, pattern);
                        Require(reference.Success, "native observation sees the admitted tile: " + result.Detail);
                        return reference.Groups[1].Value;
                    }
                    CompanionTaskSnapshot Work(string operation, params (string Key, object Value)[] args)
                    {
                        float startFeet = body.Bottom.X;
                        var step = new CompanionTaskStep(operation, Args(args));
                        var result = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, operation,
                            new[] { step }, Anchor(), Guid.NewGuid());
                        Require(result.State == "accepted", operation + ": " + result.Detail);
                        for (int tick = 0; tick < 1650 && result.IsActive; tick++)
                        {
                            scene.StepOwner(Vector2.Zero);
                            result = (CompanionTaskSnapshot)Call(host, "GetTask", profile.OwnerId, profile.Id, result.TaskId);
                        }
                        Require(result.State == "succeeded" && body.Bottom.X > startFeet + 90f,
                            "real remote work settles after body motion: " + result.State + " " + result.Detail + " at " + body.Bottom);
                        return result;
                    }
                    void FollowsAfter(CompanionTaskSnapshot work)
                    {
                        float workFeet = body.Bottom.X;
                        for (int tick = 0; tick < 42; tick++) scene.StepOwner(new Vector2(-2f, 0f));
                        for (int tick = 0; tick < 900 && body.Bottom.X - owner.Bottom.X > 94f; tick++)
                            scene.StepOwner(Vector2.Zero);
                        Require(GetOptional(actor, "TaskTravel") == null && (Guid)Get(actor, "TaskControlId") == Guid.Empty &&
                            body.Bottom.X < workFeet - 52f && Math.Abs(body.Bottom.X - owner.Bottom.X) < 96f,
                            "actual body follows the moving owner after work: " + work.Title + " from " + workFeet +
                            " to " + body.Bottom.X + "; owner=" + owner.Bottom.X);
                        Console.WriteLine("PASS remote native " + work.Title + " settles and ordinary Follow actually moves the body.");
                    }

                    var chest = Main.chest[chestIndex];
                    string prefix = $"chest:{chestIndex}:{chestX}:{floor - 2}:";
                    string chestRef = Query("resource_sources", Anchor(), ("item_type", (int)ItemID.StoneBlock)).Detail.Split('，')
                        .FirstOrDefault(row => row.StartsWith(prefix, StringComparison.Ordinal))?.Split(' ')[0];
                    Require(chestRef != null, "native chest observation yields its actual reference");
                    var take = Work("transfer_item", ("item_type", (int)ItemID.StoneBlock), ("amount", 2),
                        ("source", chestRef), ("destination", "self_inventory"));
                    Require(chest.item[0].stack == 4 && body.inventory.Sum(item => item.type == ItemID.StoneBlock ? item.stack : 0) == 2,
                        "real world chest and companion exchange exactly two stones");
                    FollowsAfter(take);
                    var put = Work("transfer_item", ("item_type", (int)ItemID.StoneBlock), ("amount", 2),
                        ("source", "self_inventory"), ("destination", chestRef));
                    Require(chest.item[0].stack == 6 && body.inventory.All(item => item.type != ItemID.StoneBlock),
                        "remote deposit consumes exactly the held stones and restores chest stock");
                    FollowsAfter(put);

                    int oldSpawnX = owner.SpawnX, oldSpawnY = owner.SpawnY;
                    int footSide = Enumerable.Range(bedLeft, 4).First(x =>
                        (bool)typeof(Player).GetMethod("IsHoveringOverABottomSideOfABed", BindingFlags.Static | BindingFlags.Public |
                            BindingFlags.NonPublic).Invoke(null, new object[] { x, floor - 1 }));
                    var bedWork = Work("use_furniture", ("action", "set_spawn"),
                        ("target", TileReference(footSide, floor - 1, TileID.Beds)));
                    Require(Math.Abs(body.SpawnX - bedLeft) < 4 && body.SpawnY == floor &&
                        Player.CheckSpawn(body.SpawnX, body.SpawnY) && owner.SpawnX == oldSpawnX && owner.SpawnY == oldSpawnY,
                        "the native bed spawn belongs to the companion: " + body.SpawnX + "," + body.SpawnY);
                    FollowsAfter(bedWork);

                    // The event needs an open arena. Remove the completed
                    // bedroom obstacle before exercising the unrelated stand.
                    for (int x = bedLeft - 2; x <= bedLeft + 10; x++)
                        for (int y = floor - 10; y < floor; y++) Main.tile[x, y].ClearEverything();
                    body.inventory[42] = new Item(ItemID.DD2ElderCrystal) { stack = 1 };
                    var crystalWork = Work("trigger_event", ("item_type", (int)ItemID.DD2ElderCrystal),
                        ("target", TileReference(standX, floor - 1, TileID.ElderCrystalStand)));
                    Require(body.inventory[42].IsAir && DD2Event.Ongoing && Main.npc.Any(npc =>
                        npc?.active == true && npc.type == NPCID.DD2EterniaCrystal), "real Old One's Army crystal and exactly one debit");
                    FollowsAfter(crystalWork);
                }
            }
            finally
            {
                if (chestIndex >= 0 && Main.chest[chestIndex] != null) Chest.RemoveChest(chestIndex);
            }

            void Terrain()
            {
                for (int x = 40; x < width - 16; x++) NativeToolsChecks.Tile(x, floor, TileID.Stone);
                var chest = Chest.CreateWorldChest(chestIndex, chestX, floor - 2);
                chest.item[0] = new Item(ItemID.StoneBlock) { stack = 6 };
                for (int x = 0; x < 2; x++)
                    for (int y = 0; y < 2; y++)
                    {
                        NativeToolsChecks.Tile(chestX + x, floor - 2 + y, TileID.Containers);
                        Main.tile[chestX + x, floor - 2 + y].frameX = (short)(18 * x);
                        Main.tile[chestX + x, floor - 2 + y].frameY = (short)(18 * y);
                    }
                for (int x = bedLeft - 2; x <= bedLeft + 10; x++)
                    for (int y = floor - 10; y < floor; y++)
                        if (x == bedLeft - 2 || x == bedLeft + 10 || y == floor - 10)
                            NativeToolsChecks.Tile(x, y, TileID.Stone);
                        else Main.tile[x, y].wall = WallID.Wood;
                var bed = TileObjectData.GetTileData(TileID.Beds, 0);
                Require(WorldGen.PlaceObject(bedLeft + bed.Origin.X, floor - 2 + bed.Origin.Y,
                    TileID.Beds, true, direction: -1), "native placement creates the actual bed");
                var stand = TileObjectData.GetTileData(TileID.ElderCrystalStand, 0);
                Require(WorldGen.PlaceObject(standX + stand.Origin.X, floor - stand.Height + stand.Origin.Y,
                    TileID.ElderCrystalStand, true), "native placement creates the actual Eternia Crystal Stand");
            }
        }
    }
}
