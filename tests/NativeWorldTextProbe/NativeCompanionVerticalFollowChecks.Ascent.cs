using System;
using System.Collections.Generic;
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
        private enum AscentTrip { Follow, Fishing, Reclose, Switch, Near, FarMark, LocalMark }

        private static Action<object, object, Player>[] AscentCases(object context)
        {
            var cases = new List<Action<object, object, Player>>();
            foreach (BaseEquipment equipment in Enum.GetValues(typeof(BaseEquipment)))
            {
                foreach (bool open in new[] { false, true })
                {
                    cases.Add((h, p, owner) => AscentCase(context, h, p, owner, equipment, open, AscentTrip.Follow));
                    cases.Add((h, p, owner) => AscentCase(context, h, p, owner, equipment, open, AscentTrip.Fishing));
                }
                if (equipment == BaseEquipment.Ordinary) continue;
                cases.Add((h, p, owner) => AscentCase(context, h, p, owner, equipment, true, AscentTrip.Reclose));
                cases.Add((h, p, owner) => AscentCase(context, h, p, owner, equipment, true, AscentTrip.Switch));
            }
            cases.Add((h, p, owner) => AscentCase(context, h, p, owner, BaseEquipment.Wings, true, AscentTrip.Near));
            cases.Add((h, p, owner) => AscentCase(context, h, p, owner, BaseEquipment.Wings, false, AscentTrip.FarMark));
            cases.Add((h, p, owner) => AscentCase(context, h, p, owner, BaseEquipment.Wings, true, AscentTrip.LocalMark));
            return cases.ToArray();
        }

        private static void AscentCase(object context, object host, object profiles, Player human,
            BaseEquipment equipment, bool open, AscentTrip trip)
        {
            var seats = Main.sittingManager;
            var drops = Main.FishDropsDB;
            var chum = Main.instance.ChumBucketProjectileHelper;
            const int deck = 88, floor = 98;
            Vector2 goal = new Vector2(RoomX(96), deck * 16);
            Vector2 start = new Vector2(RoomX(trip == AscentTrip.Near ? 105 : 113), floor * 16);
            string name = $"rise-{(int)trip}-{(int)equipment}-{(open ? 1 : 0)}";
            var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            // Returning from the guest terrain tests can leave the local
            // zone document loading. An ordinary trip must not overwrite
            // the first real receipt by restoring a stale, unready map.
            bool marked = trip == AscentTrip.LocalMark || trip == AscentTrip.FarMark;
            if (marked) EnsureNavigationWorld(host);
            var saved = marked ? zones.GetValue(null) : null;
            try
            {
                Main.sittingManager = new AnchoredEntitiesCollection();
                Main.FishDropsDB = new FishDropRuleList();
                new GameContentFishDropPopulator(Main.FishDropsDB).Populate();
                Main.instance.ChumBucketProjectileHelper = new ChumBucketProjectileHelper();
                using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, goal, () =>
                {
                    CausalBaseRoom();
                    if (!open) return;
                    for (int x = 100; x < 116; x++)
                        for (int y = 73; y < floor; y++) Main.tile[x, y] = new Tile();
                }))
                {
                    Player body = run.Body;
                    if (trip == AscentTrip.FarMark) PublishZone(host, 22, 56, 23, 58, "Move");
                    // The roof is physically absent. Only the permission map
                    // separates this trip from the paired open flight.
                    if (trip == AscentTrip.LocalMark) PublishZone(host, 101, deck - 2, 115, deck, "Move");
                    var published = zones.GetValue(null);
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    if (equipment == BaseEquipment.Wings) body.armor[3] = new Item(ItemID.CreativeWings);
                    if (equipment == BaseEquipment.FlyingMount)
                    {
                        body.inventory[24] = new Item(ItemID.CosmicCarKey);
                        body.mount.SetMount(MountID.UFO, body);
                        body.Bottom -= new Vector2(0, 20);
                        Require(body.mount.Active && body.mount.Type == MountID.UFO, "begin in real UFO flight");
                    }
                    // The original stand is a movement contract. No fake pond,
                    // cast, catch, or manually assigned hold state is needed.
                    bool fish = trip == AscentTrip.Fishing || trip == AscentTrip.Switch;
                    if (fish)
                    {
                        body.inventory[0] = new Item(ItemID.WoodFishingPole);
                        body.inventory[55] = new Item(ItemID.Worm) { stack = 30 };
                        Require((bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, true) &&
                            (Vector2)Get(Get(run.Actor, "Fishing"), "RequestedFeet") == goal, "request original stand");
                    }
                    Type planner = NavigationType(host.GetType().Assembly, "CompanionRoutePlanner");
                    var full = planner.GetProperty("CellsThisTick", ReflectionMembers);
                    var refresh = planner.GetProperty("RefreshCellsThisTick", ReflectionMembers);
                    int total = 0, peak = 0, captures = 0, partial = 0;
                    int slot = 0, center = -1, arrival = -1, tail = 0, lift = -1, losses = 0;
                    bool closed = !open || trip == AscentTrip.LocalMark, dropped = false;
                    for (int t = 0; t < 640 && (arrival < 0 || t <= arrival + 90); t++)
                    {
                        Main.sittingManager.ClearPlayerAnchors();
                        if (t == 12 && trip == AscentTrip.Reclose)
                        {
                            // Short wings need a real run-up. The mount lifts
                            // immediately. Restore the obstruction in both states.
                            Require(equipment == BaseEquipment.FlyingMount ? lift >= 0 : body.Bottom.X < start.X,
                                "roof must return during actual lift or run-up");
                            CausalBaseRoom();
                            closed = true;
                            Require(!Collision.SolidCollision(body.position, body.width, body.height), "no wall placed inside body");
                        }
                        if (t == 72 && trip == AscentTrip.Switch)
                        {
                            Require(body.Bottom.Y < floor * 16 - 32 && body.Bottom.X > 1600 && human.Bottom == goal &&
                                (bool)Call(host, "SetFishing", profile.OwnerId, profile.Id, false),
                                "switch to the same real owner while crossing in mid-air");
                            fish = false;
                        }
                        run.Step();
                        if (marked)
                            Require(ReferenceEquals(published, zones.GetValue(null)) && (trip != AscentTrip.LocalMark ||
                                body.Right.X <= 101 * 16 || body.Left.X >= 116 * 16 ||
                                body.Top.Y >= (deck + 1) * 16 || body.Bottom.Y <= (deck - 2) * 16),
                                "the restriction stays published and blocks actual body overlap");
                        int bulk = (int)full.GetValue(null);
                        int local = (int)refresh.GetValue(null);
                        if (bulk > 0) captures++;
                        total += bulk;
                        partial += local;
                        peak = Math.Max(peak, local);
                        Vector2 feet = body.Bottom;
                        if (body.velocity.Y < -.1f && lift < 0) lift = t;
                        if (closed && feet.X >= 102 * 16 && feet.X < 105 * 16 &&
                            feet.Y >= deck * 16 && feet.Y <= (floor - 4) * 16) slot++;
                        if (center < 0 && Math.Abs(feet.X - 79 * 16) <= 18 && Math.Abs(feet.Y - deck * 16) <= 14)
                            center = t;
                        if (trip == AscentTrip.Switch && !fish && OnFloor(body, floor)) dropped = true;
                        var activity = GetOptional(run.Actor, "Fishing");
                        bool arrived = fish ? activity != null && (bool)Get(activity, "Hold") &&
                            (Vector2)Get(activity, "FeetGoal") == goal && (Vector2)Get(activity, "RequestedFeet") == goal :
                            activity == null && Math.Abs(feet.X - goal.X) <= OrdinaryFollowSpacing;
                        arrived &= OnFloor(body, deck) && human.Bottom == goal;
                        if (arrived && arrival < 0) arrival = t;
                        if (!arrived && arrival >= 0) losses++;
                        tail = arrived ? tail + 1 : 0;
                        Require(!body.dead && !human.dead && run.NativeRelocations == 0, "no death or teleport in ascent");
                    }
                    Console.WriteLine($"ASCENT {name} lift={lift} center={center} slot={slot} dropped={dropped} " +
                        $"arrival={arrival} tail={tail} lost={losses} mounted={body.mount.Active} feet={body.Bottom} " +
                        $"captures={captures} full={total} refresh={partial} peak={peak}");
                    Require(slot == 0 && !dropped && tail >= 60 && (trip != AscentTrip.Switch || !fish),
                        "stay out of the closed slot and settle on the requested level after any handoff");
                    if (closed || equipment == BaseEquipment.Ordinary)
                        Require(center >= 0, "use the connected entrance when direct flight is unavailable");
                    else
                        Require(center < 0 && arrival < 200 && lift >= 0, "keep open direct flight without a detour");
                    // On this 42 by 19 survey a single departure and one change
                    // may each need a capture. Scanning all rows every tick fails.
                    Require(captures >= 1 && captures <= 2 && total <= 2 * 42 * 19 &&
                        partial > 0 && partial < 42 * 19 * 40 && peak < 42 * 19,
                        "reuse the team capture and refresh the actual swept region during travel");
                }
            }
            finally
            {
                if (marked) zones.SetValue(null, saved);
                Main.sittingManager = seats;
                Main.FishDropsDB = drops;
                Main.instance.ChumBucketProjectileHelper = chum;
            }
        }
    }
}
