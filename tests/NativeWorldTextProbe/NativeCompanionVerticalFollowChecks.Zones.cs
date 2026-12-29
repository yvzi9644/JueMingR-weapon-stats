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
        // Publish deterministic maps into this isolated simulation only.
        // Player.Update, follow decisions, input delivery and terrain stay live.
        private static void RunZoneChecks(object context, object host, object profiles, Player human)
        {
            var assembly = host.GetType().Assembly;
            var current = NavigationType(assembly, "CompanionZones").GetField("current", ReflectionMembers);
            var original = current.GetValue(null);
            void Publish(int left, int top, int right, int bottom, string mask) =>
                PublishZone(host, left, top, right, bottom, mask);

            const int floor = 80, wall = 65;
            var start = new Vector2(48 * 16, floor * 16);
            var owner = new Vector2(82 * 16, floor * 16);
            try
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, "zone-edge", start, owner,
                    () => Fill(20, 110, floor, TileID.Stone)))
                {
                    var body = run.Body;
                    for (int i = 0; i < 14; i++) run.Step();
                    Require(body.Center.X > start.X, "empty rules preserve the real follow input before editing");
                    Publish(wall, floor - 25, wall, floor - 1, "Move");
                    var grid = NavigationType(assembly, "CompanionRouteGrid").GetMethod("Capture", ReflectionMembers)
                        .Invoke(null, new object[] { body, Get(Get(run.Actor, "Mobility"), "Observed"), body.Bottom, owner,
                            (uint)Main.GameUpdateCount, true });
                    Require(!(bool)Call(grid, "Support", wall, floor - 1) && !(bool)Call(grid, "Standable", wall, floor),
                        "marked air blocks body clearance without creating a floor");
                    var search = NavigationType(assembly, "CompanionRoutePlanner").GetMethod("Search", ReflectionMembers);
                    Require(Get(search.Invoke(null, new[] { grid }), "Status").ToString() != "Reached",
                        "the production worker cannot route through a marked wall");
                    for (int i = 0; i < 180; i++)
                    {
                        run.Step();
                        Require(body.Right.X <= wall * 16, $"hidden move zone blocks shoulder and braking drift on tick {i}, x={body.Right.X}");
                    }
                    Require(body.Center.X > (wall - 5) * 16, "follow approaches the permitted edge");
                    Publish(0, 0, 0, 0, "None");
                    for (int i = 0; i < 140; i++) run.Step();
                    Require(body.Left.X > (wall + 1) * 16, "deleting the wall resumes the same follow activity");

                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior { Follow = false, AttackEnabled = false }),
                        "switch to standby for passive entry");
                    for (int i = 0; i < 24; i++) run.Step();
                    int inside = (int)(body.Center.X / 16f);
                    Publish(inside - 3, floor - 8, inside + 2, floor - 1, "Move");
                    var before = body.position;
                    run.Step();
                    Require(Vector2.Distance(before, body.position) < 12, "painting over a body does not eject it");
                    for (int i = 0; i < 125; i++) run.Step();
                    Require((body.Right.X <= (inside - 3) * 16 || body.Left.X >= (inside + 3) * 16) &&
                        run.NativeRelocations == 0, "standby walks out without a teleport or a return to the old anchor");

                    var landing = host.GetType().GetMethod("WormholeDestination", ReflectionMembers);
                    var destination = new object[] { body, human, Vector2.Zero };
                    Publish(82, floor - 3, 82, floor - 3, "Move");
                    Require((bool)landing.Invoke(null, destination) &&
                        (((Vector2)destination[2]).X + body.width <= 82 * 16 || ((Vector2)destination[2]).X >= 83 * 16),
                        "a head-only restriction diverts the real recall landing");
                    Publish(70, floor - 16, 94, floor, "Move");
                    Require(!(bool)landing.Invoke(null, destination), "no recall admission when all nearby candidates are forbidden");
                }
                using (var run = new NativeFollowWorld(context, host, profiles, human, "zone-door", start, owner, () =>
                {
                    Fill(20, 110, floor, TileID.Stone);
                    Fill(20, 110, floor - 4, TileID.Stone);
                    Require(TileObject.CanPlace(wall, floor - 3, TileID.ClosedDoor, 0, 1, out var choice) &&
                        TileObject.Place(choice), "place real door");
                    WorldGen.SquareTileFrame(wall, floor - 2);
                }))
                {
                    Publish(wall, floor - 3, wall, floor - 3, "Interact");
                    for (int i = 0; i < 145; i++) run.Step();
                    Require(Main.tile[wall, floor - 2].type == TileID.ClosedDoor && run.Body.Right.X <= wall * 16,
                        "one protected top tile prevents opening the multi-cell door");
                    Require(WorldGen.OpenDoor(wall, floor - 2, 1), "external owner opens the protected door");
                    for (int i = 0; i < 155; i++) run.Step();
                    Require(Main.tile[wall, floor - 2].type == TileID.OpenDoor && run.Body.Left.X > (wall + 1) * 16,
                        "already open interaction-only door is traversable and remains open");
                }
                using (var run = new NativeFollowWorld(context, host, profiles, human, "zone-jump", start, owner,
                    () => Fill(20, 110, floor, TileID.Stone)))
                {
                    Publish(wall, floor - 1, wall, floor - 1, "Move");
                    bool over = false;
                    for (int i = 0; i < 300; i++)
                    {
                        run.Step();
                        if (run.Body.Right.X <= wall * 16 || run.Body.Left.X >= (wall + 1) * 16) continue;
                        Require(run.Body.Bottom.Y <= (floor - 1) * 16, "native jump clears the marked tile with both feet");
                        over = true;
                    }
                    Require(over && run.Body.Left.X > (wall + 1) * 16 && run.NativeRelocations == 0,
                        $"follow jumps over a low forbidden strip, final feet={run.Body.Bottom}");
                }
                using (var run = new NativeFollowWorld(context, host, profiles, human, "zone-fall",
                    start - new Vector2(0, 9 * 16), start, () => Fill(20, 110, floor, TileID.Stone)))
                {
                    var body = run.Body;
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior { Follow = false, AttackEnabled = false }),
                        "standby does not follow an owner placed in the pit");
                    Publish(43, floor - 4, 51, floor - 1, "Move");
                    body.velocity.Y = 7f;
                    bool entered = false, exited = false;
                    for (int i = 0; i < 145; i++)
                    {
                        var before = body.position;
                        run.Step();
                        bool inside = body.Bottom.Y > (floor - 4) * 16 && body.Right.X > 43 * 16 && body.Left.X < 52 * 16;
                        Require(!inside || !exited, "standby never returns to a restricted anchor");
                        entered |= inside;
                        exited |= entered && !inside && OnFloor(body, floor);
                        Require(Vector2.Distance(before, body.position) <= 14, "no forced position correction during passive entry");
                    }
                    Require(entered && exited && run.NativeRelocations == 0,
                        $"gravity carries a standby actor in, then ordinary inputs walk it out, feet={body.Bottom}");
                }
                Publish(0, 0, 0, 0, "None");
                using (var run = new Scenario(host, profiles, human, "zone-combat", RoomX(60), floor,
                    () => Fill(30, 110, floor, TileID.Stone)))
                {
                    var patch = new Harmony("JueMingR.Tests.Companions.ZoneTarget");
                    var nav = Navigator(run.Actor);
                    var body = run.Body;
                    offeredTarget = new NPC { active = true, width = 32, height = 42 };
                    offeredTarget.Center = body.Center + new Vector2(176, 0);
                    try
                    {
                        patch.Patch(Get(run.Actor, "Behavior").GetType().GetMethod("DecideMobility", ReflectionMembers),
                            prefix: new HarmonyMethod(typeof(NativeCompanionVerticalFollowChecks), nameof(OfferTarget)));
                        for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                        Require(GetOptional(nav, "tacticalGoal") is Vector2 && body.controlRight,
                            "ordinary tactical movement is in progress before the edit");
                        int edge = (int)(body.Right.X / 16) + 2;
                        Publish(edge, floor - 12, edge + 8, floor - 1, "Move");
                        for (int i = 0; i < 75; i++)
                        {
                            run.StepOwner(Vector2.Zero);
                            Require(body.Right.X <= edge * 16 &&
                                (!(GetOptional(nav, "tacticalGoal") is Vector2 target) || target.X + body.width * .5f <= edge * 16),
                                "editing a zone retires an active combat opening and prevents reusing it");
                        }
                    }
                    finally { patch.UnpatchAll(patch.Id); offeredTarget = null; }
                }
                CheckZoneStorage(host, profiles, human);
                Console.WriteLine("ZONE ACTIONS PASS route, braking, standby, recall, door, jump, passive fall, combat opening");
            }
            finally { current.SetValue(null, original); }
        }
    }
}
