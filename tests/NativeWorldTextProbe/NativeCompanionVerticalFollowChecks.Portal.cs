using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // The entry is behind the actor. Walking towards the owner cannot
        // activate it accidentally, and an invalid pair still has a free road.
        private static void PortalFollow(object context, object host, object profiles, Player human, string scene)
        {
            const int floor = 80;
            var start = new Vector2(RoomX(60), floor * 16);
            var goal = new Vector2(RoomX(122), floor * 16);
            // The ledge pair differs only by a lava layer under a clear
            // exit. A dry tunnel remains open for walking below both scenes.
            bool ledge = scene == "raised" || scene == "flooded";
            bool expected = scene == "paired" || scene == "raised";
            var exit = new Vector2(RoomX(111), (floor - (ledge ? 10 : 5)) * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "gate-" + scene,
                start, goal, () =>
                {
                    Fill(24, 135, floor, TileID.Stone);
                    if (!ledge) return;
                    Fill(98, 119, floor - 6, TileID.Stone);
                    if (scene == "flooded")
                        for (int x = 98; x <= 119; ++x)
                        {
                            var lava = Main.tile[x, floor - 7];
                            lava.lava(true);
                            lava.liquid = 255;
                        }
                }, 190))
            {
                var body = run.Body;
                var entry = new Vector2(RoomX(55), body.Center.Y);
                int first = Array.FindIndex(Main.projectile, x => x != null && !x.active);
                int last = Array.FindIndex(Main.projectile, first + 1, x => x != null && !x.active);
                Require(first >= 0 && last > first && last < 1000, "two native portal slots");
                var oldFirst = Main.projectile[first];
                var oldLast = Main.projectile[last];
                var zones = NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers);
                var oldZones = zones.GetValue(null);
                var players = (int[])typeof(PortalHelper).GetField("PortalCooldownForPlayers", ReflectionMembers).GetValue(null);
                var npcs = (int[])typeof(PortalHelper).GetField("PortalCooldownForNPCs", ReflectionMembers).GetValue(null);
                var savedPlayers = (int[])players.Clone();
                var savedNpcs = (int[])npcs.Clone();
                try
                {
                    if (scene == "blocked") BroomDoorTile(111, floor - 5, TileID.Stone);
                    if (scene == "entry-zone") PublishZone(host, 55, floor - 2, 55, floor - 2, "Interact");
                    if (scene == "exit-zone") PublishZone(host, 111, floor - 5, 112, floor - 5, "Move");
                    Main.projectile[first] = NativeCompanionMobilityChecks.Portal(entry, human.whoAmI, first, 0, MathHelper.PiOver2);
                    if (scene != "missing")
                        Main.projectile[last] = NativeCompanionMobilityChecks.Portal(exit, human.whoAmI, last, 1, -MathHelper.PiOver2);
                    players[human.whoAmI] = 0;
                    var work = new FacilityWork(run.Actor);
                    int aimed = -1, crossed = -1, stable = 0, peak = 0;
                    float nearest = float.MaxValue;
                    bool touchedLava = false, landedAbove = false;
                    for (int tick = 0; tick < 600 && stable < 20; ++tick)
                    {
                        PortalHelper.UpdatePortalPoints();
                        var before = body.Center;
                        run.Step();
                        work.Sample(tick, stable > 0);
                        touchedLava |= body.lavaWet;
                        landedAbove |= ledge && OnFloor(body, floor - 6);
                        peak = Math.Max(peak, (int)Get(Navigator(run.Actor), "TransportCells"));
                        nearest = Math.Min(nearest, Vector2.Distance(before, entry));
                        if (aimed < 0 && body.controlLeft && body.Center.X < start.X - 16) aimed = tick;
                        if (crossed < 0 && run.NativeRelocations != 0)
                        {
                            crossed = tick;
                            Console.WriteLine($"PORTAL {scene} tick={tick} from={before} to={body.Center} cd={players[human.whoAmI]}");
                            Require(Vector2.Distance(before, entry) < 24 && Vector2.Distance(body.Center, exit) < 32 &&
                                players[human.whoAmI] > 0, "the native portal collision leads to the matching exit");
                        }
                        stable = OnFloor(body, floor) && Math.Abs(body.Bottom.X - goal.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) < .25f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"PORTAL {scene} aimed={aimed} nearest={nearest} crossed={crossed} stable={stable} " +
                        $"lava={touchedLava} ledge={landedAbove} feet={body.Bottom} owner={human.Bottom} relocations={run.NativeRelocations} peak={peak}");
                    work.Verify(scene, portal: scene != "missing", landing: expected);
                    Require(stable == 20 && Vector2.Distance(human.Bottom, goal) < 2 && !body.dead && peak <= 128 &&
                        !touchedLava && landedAbove == (scene == "raised") &&
                        (expected ? aimed >= 0 && crossed > aimed && run.NativeRelocations == 1 :
                        aimed < 0 && nearest > 60 && run.NativeRelocations == 0),
                        "only a legal paired portal can divert a follower off the walking route: " + scene);
                }
                finally
                {
                    zones.SetValue(null, oldZones);
                    Main.projectile[first] = oldFirst;
                    Main.projectile[last] = oldLast;
                    PortalHelper.UpdatePortalPoints();
                    savedPlayers.CopyTo(players, 0);
                    savedNpcs.CopyTo(npcs, 0);
                }
            }
        }
    }
}
