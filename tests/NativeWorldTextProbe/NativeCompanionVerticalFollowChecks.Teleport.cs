using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void TeleportSafety(object context, object host, object profiles, Player human)
        {
            const int floor = 90;
            using (var run = new NativeFollowWorld(context, host, profiles, human, "rod-ownership",
                new Vector2(RoomX(60), floor * 16), new Vector2(RoomX(89), floor * 16),
                () => Fill(46, 110, floor, TileID.Stone)))
            {
                int slot = human.selectedItem;
                var prior = human.inventory[slot];
                try
                {
                    human.inventory[slot] = new Item(ItemID.RodOfHarmony);
                    for (int frame = 0; frame < 8; frame++) run.Step();
                    var observed = Get(Get(run.Actor, "Mobility"), "Observed");
                    Require(!(bool)Get(observed, "CanUseRod") && (int)Get(observed, "RodSlot") < 0 &&
                        run.NativeRelocations == 0, "a companion cannot borrow the owner's teleport rod");
                }
                finally { human.inventory[slot] = prior; }
            }
            foreach (string scene in new[] { "discord", "harmony", "chaos", "zone", "busy" })
                RodTravel(context, host, profiles, human, scene);
            foreach (string scene in new[] { "missing", "zone", "reject", "walk", "forbid", "dense", "wrong-source", "forbidden-neighbor", "valid-overlap" })
                PylonTravelLimits(context, host, profiles, human, scene);
        }

        private static void RodTravel(object context, object host, object profiles, Player human, string scene)
        {
            const int floor = 80, slot = 21;
            Vector2 start = new Vector2(RoomX(59), floor * 16), goal = new Vector2(RoomX(79), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "rod-" + scene, start, goal,
                () => Fill(44, 102, floor, TileID.Stone)))
            {
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var original = zones.GetValue(null);
                try
                {
                    var body = run.Body;
                    int prior = body.selectedItem;
                    if (scene == "zone") PublishZone(host, 78, floor - 2, 80, floor - 1, "Move");
                    var rod = new Item(scene == "harmony" ? ItemID.RodOfHarmony : ItemID.RodofDiscord);
                    body.inventory[slot] = rod;
                    if (scene == "chaos") body.AddBuff(BuffID.ChaosState, 300);
                    var mobility = Get(run.Actor, "Mobility");
                    int arrived = -1, hp = body.statLife;
                    for (int t = 0; t < 88; ++t)
                    {
                        if (scene == "busy") body.inventoryChestStack[slot] = true;
                        run.Step();
                        if (arrived < 0 && run.NativeRelocations > 0)
                        {
                            arrived = t;
                            Require(Get(mobility, "Action").ToString() == "Rod" && Get(mobility, "Result").ToString() == "Completed" &&
                                Vector2.Distance(body.Bottom, goal) < 4, "the owned rod receives its real target and native result");
                        }
                    }
                    Console.WriteLine($"ROD {scene} arrived={arrived} relocations={run.NativeRelocations} hp={body.statLife} selection={body.selectedItem}/{prior}");
                    bool permitted = scene == "discord" || scene == "harmony";
                    Require(run.NativeRelocations == (permitted ? 1 : 0) && body.statLife >= hp && body.selectedItem == prior &&
                        body.inventory[slot].type == rod.type && (!permitted || (body.FindBuffIndex(BuffID.ChaosState) >= 0) == (scene == "discord")),
                        "ownership, chaos, selected hand, reservations and forbidden landing: " + scene);
                }
                finally { zones.SetValue(null, original); }
            }
        }

        private static void PylonTravelLimits(object context, object host, object profiles, Player human, string scene)
        {
            const int floor = 80, row = floor - 4, source = 53, destination = 76;
            var old = Main.PylonSystem;
            var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var original = zones.GetValue(null);
            double surface = Main.worldSurface;
            var first = Main.npc[0]; var second = Main.npc[1];
            try
            {
                Main.PylonSystem = new TeleportPylonsSystem();
                Main.worldSurface = row - 12;
                if (NetManager.Instance.GetModule<NetTeleportPylonModule>() == null) NetManager.Instance.Register<NetTeleportPylonModule>();
                using (var run = new NativeFollowWorld(context, host, profiles, human, "t-" + scene,
                    new Vector2(RoomX(source), floor * 16), new Vector2(RoomX(86), floor * 16),
                    () => Fill(44, 102, floor, TileID.Stone)))
                {
                    Main.npc[0] = new NPC();
                    Main.npc[1] = new NPC();
                    bool overlap = scene == "wrong-source" || scene == "forbidden-neighbor" || scene == "valid-overlap";
                    TeleportPylonInfo exit = default;
                    if (overlap)
                    {
                        // C is usable and A, B and C are all in range. The
                        // vanilla request has no way to name A, so even C can
                        // satisfy the server's search for a source.
                        NativeCompanionFacilityFollowChecks.PlacePylon(source, row,
                            scene == "wrong-source" ? TeleportPylonType.Jungle : TeleportPylonType.Underground);
                        NativeCompanionFacilityFollowChecks.PlacePylon(62, row, TeleportPylonType.Victory);
                        exit = NativeCompanionFacilityFollowChecks.PlacePylon(destination, row,
                            scene == "wrong-source" ? TeleportPylonType.Underground : TeleportPylonType.Underworld);
                        Main.npc[0] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Guide, 0, source + 3, floor);
                        Main.npc[1] = NativeCompanionFacilityFollowChecks.PylonResident(NPCID.Merchant, 1, source + 4, floor);
                        if (scene == "forbidden-neighbor") PublishZone(host, 62, row, 64, row + 3, "Interact");
                    }
                    else if (scene == "dense")
                    {
                        // All registered vanilla types, close together and
                        // deliberately too short a trip to beat a walk.
                        for (int i = 0; i < (int)TeleportPylonType.Count; i++)
                            NativeCompanionFacilityFollowChecks.PlacePylon(49 + (i % 4) * 3, row - 5 * (i / 4), (TeleportPylonType)i);
                    }
                    else if (scene != "missing")
                    {
                        NativeCompanionFacilityFollowChecks.PlacePylon(source, row, TeleportPylonType.Victory);
                        NativeCompanionFacilityFollowChecks.PlacePylon(destination, row, TeleportPylonType.Underground);
                    }
                    if (scene == "zone") PublishZone(host, source, row, source + 2, row + 3, "Interact");
                    var task = R5SubmitMove(host, run.Actor, human);
                    var job = Get(run.Actor, "TaskWork");
                    var mode = scene == "walk" ? "Walk" : scene == "forbid" ? "ForbidPylon" : scene == "dense" ? "Automatic" : "RequirePylon";
                    Set(job, "TravelMethod", Enum.Parse(Get(job, "TravelMethod").GetType(), mode));
                    if (scene != "dense")
                    {
                        Set(job, "SourcePylon", new Point(source, row));
                        Set(job, "DestinationPylon", new Point(destination, row));
                    }
                    Call(host, "ApplyTaskTravelMethod", run.Actor, job);
                    int refusals = 0, last = -1;
                    int peak = 0, surveys = 0, priorSurvey = -15;
                    var navigator = Get(Get(run.Actor, "Behavior"), "Navigator");
                    int registrations = Main.PylonSystem.Pylons.Count;
                    string status = null;
                    var mobility = Get(run.Actor, "Mobility");
                    for (int tick = 0; tick < 440; tick++)
                    {
                        run.Step();
                        int work = (int)Get(navigator, "FacilityPylonPairs");
                        peak = Math.Max(peak, work);
                        Require(work <= registrations * registrations, "at most one pylon pair sweep per decision");
                        if (scene == "dense" && work > 0)
                        {
                            Require(tick - priorSurvey >= 15, "an unchanged pylon table is not surveyed every frame");
                            priorSurvey = tick;
                            surveys++;
                        }
                        if (Get(mobility, "Action").ToString() == "Pylon" && Get(mobility, "Result").ToString() == "Rejected" &&
                            (int)Get(mobility, "Sequence") != last)
                        { last = (int)Get(mobility, "Sequence"); refusals++; }
                        status = R5MoveState(host, run.Actor, task);
                        if (status == "failed" || status == "succeeded") break;
                    }
                    Console.WriteLine($"PYLON LIMIT {scene} attempts={refusals} state={status} transfers={run.NativeRelocations} peak={peak} surveys={surveys}");
                    if (scene == "dense") Require(registrations == (int)TeleportPylonType.Count && peak == registrations * registrations &&
                        surveys >= 2, "a full pylon table takes bounded periodic surveys");
                    if (scene == "walk" || scene == "forbid") Require(peak == 0, "prohibited pylon planning stays inactive");
                    if (overlap)
                    {
                        bool legal = scene == "valid-overlap";
                        Require(run.NativeRelocations == (legal ? 1 : 0) && status == (legal ? "succeeded" : "failed") &&
                            (bool)Call(navigator, "HasTaskPylonReceipt", task.TaskId, (Point?)new Point(source, row),
                                (Point?)new Point(destination, row)) == legal,
                            "the named tower must be usable without borrowing an excluded neighbor: " + scene);
                        if (!legal)
                        {
                            var before = run.Body.position;
                            Main.PylonSystem.HandleTeleportRequest(exit, run.Body.whoAmI);
                            Require(Vector2.Distance(before, run.Body.position) > 160f,
                                "the vanilla destination alone would have accepted another source: " + scene);
                        }
                        return;
                    }
                    Require(run.NativeRelocations == 0 && refusals == (scene == "reject" ? 3 : 0) &&
                        status == (mode == "RequirePylon" ? "failed" : "succeeded"),
                        "required travel distinguishes absent, forbidden and rejected pylons from an ordinary walk: " + scene);
                }
            }
            finally
            {
                zones.SetValue(null, original);
                Main.npc[0] = first; Main.npc[1] = second;
                Main.PylonSystem = old;
                Main.worldSurface = surface;
            }
        }
    }
}
