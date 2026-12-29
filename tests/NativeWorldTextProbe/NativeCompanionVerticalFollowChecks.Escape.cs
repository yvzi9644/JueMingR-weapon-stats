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
        private static void EscapeMemory(object context, object host, object profiles, Player human)
        {
            const int floor = 86, barrier = 70;
            var start = new Vector2(RoomX(63), floor * 16);
            var goal = new Vector2(RoomX(79), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "escape-retry", start, goal, () =>
            {
                Fill(42, 96, floor, TileID.Stone);
                for (int row = floor - 15; row < floor; row++) Fill(barrier, barrier, row, TileID.Stone);
            }))
            {
                var nav = Navigator(run.Actor);
                int contact = -1, away = -1, across = -1, peak = 0;
                float most = start.X;
                for (int tick = 0; tick < 300; tick++)
                {
                    run.Step(0);
                    var body = run.Body;
                    peak = Math.Max(peak, (int)Get(nav, "EscapeReads"));
                    most = Math.Max(most, body.Right.X);
                    if (body.Right.X >= barrier * 16 - 1 && contact < 0) contact = tick;
                    if (contact >= 0 && away < 0 && body.controlLeft && body.Right.X < most - 8) away = tick;
                    Require(body.Right.X <= barrier * 16 && !body.dead, "an escape retry cannot pass the sealed wall");
                }
                int attempts = (int)Get(nav, "revision");
                int failures = (int)Get(nav, "EscapeFailures"), reused = (int)Get(nav, "EscapeReuses");
                var peerStart = run.Body.Bottom;
                run.JoinPeer("escape-peer", peerStart);
                var peer = Navigator(run.PeerActor);
                Require(GetOptional(peer, "failures") == null && (int)Get(peer, "EscapeFailures") == 0,
                    "another native follower joining the same wall has no borrowed movement failures");
                for (int row = floor - 15; row < floor; row++) Main.tile[barrier, row] = new Tile();
                int peerAcross = -1;
                for (int tick = 0; tick < 180; tick++)
                {
                    run.Step(0);
                    if (across < 0 && run.Body.Left.X > barrier * 16) across = tick;
                    if (peerAcross < 0 && run.Peer.Left.X > barrier * 16) peerAcross = tick;
                    if (across >= 0 && peerAcross >= 0) break;
                }
                Console.WriteLine($"ESCAPE retry contact={contact} away={away} starts={attempts} editedCross={across} recorded={failures} reused={reused} peak={peak}");
                Require(contact >= 0 && away > contact && attempts <= 8 && across >= 0 && peerAcross >= 0 && run.NativeRelocations == 0,
                    "confirmed obstruction permits a bounded change of direction and reopens on a physical terrain edit");
                Require(failures > 0 && reused > 0 && peak > 0 && peak <= 7 * 40 &&
                    (int)Get(peer, "EscapeReuses") == 0 && GetOptional(peer, "failures") == null,
                    "only the body with a failed attempt budgets a local recheck and uses the result");
            }
            EscapeBump(context, host, profiles, human, false);
            EscapeBump(context, host, profiles, human, true);
            BottomRoad(context, host, profiles, human, Height - 44);
            BottomRoad(context, host, profiles, human, Height - 41);
            TurnHistory(host);
        }

        // Mechanism controls on fresh navigators, separate from the native
        // wall, landing and second-player observations above.
        private static void TurnHistory(object host)
        {
            bool Repeats(float turn, float end, uint time, int noProgress, long progress, float goalShift)
            {
                var nav = Make(NavigationType(host.GetType().Assembly, "CompanionNavigator"));
                Set(nav, "bodyWidth", 20);
                Set(nav, "NoProgressFrames", noProgress);
                var goal = new Vector2(256, 0);
                Set(nav, "lastGoal", goal);
                bool Change(int direction, float x, uint at)
                {
                    var step = Get(nav, "program");
                    Set(step, "Direction", direction);
                    Set(nav, "program", step);
                    return (bool)Call(nav, "RepeatedTurn", new Vector2(x, 0), at);
                }
                Require(!Change(1, 0, 0) && !Change(-1, turn, 18), "one reversal cannot establish a repeated turn");
                Set(nav, "progressSequence", progress);
                Set(nav, "lastGoal", goal + new Vector2(goalShift, 0));
                return Change(1, end, time);
            }
            Require(Repeats(36, 2, 40, 40, 0, 0) && !Repeats(12, 2, 40, 40, 0, 0) &&
                !Repeats(36, 16, 40, 40, 0, 0) && !Repeats(36, 2, 180, 40, 0, 0) &&
                !Repeats(36, 2, 40, 1, 0, 0) && !Repeats(36, 2, 40, 40, 1, 0) &&
                !Repeats(36, 2, 40, 40, 0, 32), "only a repeated approach without progress to the same target counts");
            Console.WriteLine("ESCAPE mechanism turn cycle accepted, short turn, distant return, age, recent progress and goal change rejected");
        }

        private static void BottomRoad(object context, object host, object profiles, Player human, int floor)
        {
            var start = new Vector2(RoomX(64), floor * 16);
            var goal = new Vector2(RoomX(78), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "bottom-road-" + floor, start, goal,
                () => Fill(52, 90, floor, TileID.Stone)))
            {
                var nav = Navigator(run.Actor);
                int supported = 0, moving = 0;
                for (int i = 0; i < 100; i++)
                {
                    run.Step(0);
                    if ((bool)Get(nav, "Supported")) supported++;
                    if (run.Body.controlRight && run.Body.velocity.X > 0) moving++;
                    Require(Math.Abs(run.Body.Bottom.Y - start.Y) < .1f && run.Body.Bottom.Y <= Main.bottomWorld - 640f,
                        "a loaded bottom road is walked on its real surface within the player border");
                }
                Console.WriteLine($"ESCAPE bottom road floor={floor} supported={supported} moving={moving} distance={run.Body.Bottom.X - start.X}");
                Require(supported >= 98 && moving > 20 && run.Body.Bottom.X > start.X + 128f && run.NativeRelocations == 0,
                    "native support and horizontal follow survive a collision margin reaching the bottom rows");

                // Remove a real cell in that margin, without running the
                // player's own Update which can allocate null tiles.
                var body = run.Body;
                int x = (int)(body.position.X / 16) - 2;
                var saved = Main.tile[x, floor + 2];
                var owner = human.Bottom;
                int mode = Main.netMode;
                var sections = Main.sectionManager;
                try
                {
                    var support = NavigationType(host.GetType().Assembly, "CompanionNativeContact").GetMethod("ObservedSupport", ReflectionMembers);
                    Main.netMode = 1;
                    Main.sectionManager = new WorldSections(2, 2);
                    Require(!(bool)support.Invoke(null, new object[] { body }), "allocation does not make a remote floor known");
                    Main.sectionManager.SetSectionLoaded(0, 0);
                    Require((bool)support.Invoke(null, new object[] { body }), "receipt restores contact on the same physical floor");
                    Main.netMode = mode;
                    Main.sectionManager = sections;
                    Main.tile[x, floor + 2] = null;
                    var brain = Make(NavigationType(host.GetType().Assembly, "CompanionBehaviorHost"));
                    human.Bottom = body.Bottom + new Vector2(160, 0);
                    var frame = NativeCompanionBehaviorChecks.DecideObserved(brain, body, human, new CompanionBehavior(), true);
                    Require((int)Get(frame, "Move") == 0 && !(bool)Get(frame, "Jump") && !(bool)Get(frame, "Drop") &&
                        Main.tile[x, floor + 2] == null, "a truly unknown bottom margin still withholds input and stays unallocated");
                }
                finally
                {
                    Main.netMode = mode;
                    Main.sectionManager = sections;
                    Main.tile[x, floor + 2] = saved;
                    human.Bottom = owner;
                }
            }
        }

        private static void EscapeBump(object context, object host, object profiles, Player human, bool turn)
        {
            const int floor = 82, wall = 68, ceiling = floor - 5;
            var start = new Vector2(wall * 16 - 10, floor * 16);
            var goal = new Vector2(RoomX(76), floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "escape-bump-" + turn, start, goal, () =>
            {
                Fill(48, 92, floor, TileID.Stone);
                for (int row = floor - 4; row < floor; row++) Fill(wall, wall, row, TileID.Stone);
            }))
            {
                var nav = Navigator(run.Actor);
                int launched = -1, hit = -1, returned = -1, crossed = -1, again = -1, shifted = -1;
                bool risingRight = false;
                for (int tick = 0; tick < 240; tick++)
                {
                    var body = run.Body;
                    float oldY = body.velocity.Y;
                    run.Step(0);
                    if (launched < 0 && body.controlJump && body.velocity.Y < -2)
                    {
                        launched = tick;
                        Require(body.controlRight, "the first jump pressed right at launch");
                        Require(body.Top.Y > 16 * (ceiling + 1), "the edited roof starts clear of the native body");
                        Fill(wall - 3, wall - 1, ceiling, TileID.Stone);
                    }
                    if (launched >= 0 && hit < 0 && oldY < -.1f && Math.Abs(body.Top.Y - 16 * (ceiling + 1)) < 1)
                        hit = tick;
                    if (hit >= 0 && returned < 0 && OnFloor(body, floor) && (int)Get(nav, "EscapeFailures") > 0)
                        returned = tick;
                    // Removing the roof before touchdown leaves identical
                    // terrain between recording and retry. A late removal
                    // instead invalidates the memory before expiry.
                    if (turn ? hit >= 0 && tick == hit + 1 : returned >= 0 && tick == returned + 2)
                        for (int x = wall - 3; x < wall; x++) Main.tile[x, ceiling] = new Tile();
                    if (returned >= 0 && tick > returned && again < 0 && body.controlJump && body.velocity.Y < -2)
                    {
                        again = tick;
                        risingRight = body.controlRight;
                    }
                    if (again >= 0 && shifted < 0 && body.controlRight && body.Bottom.Y < (floor - 4) * 16)
                        shifted = tick;
                    if (again > 0 && body.Left.X > (wall + 1) * 16 && OnFloor(body, floor))
                    { crossed = tick; break; }
                }
                Console.WriteLine($"ESCAPE bump turn={turn} launch={launched} nativeHit={hit} return={returned} retry={again} shifted={shifted} crossed={crossed} failures={Get(nav, "EscapeFailures")} uses={Get(nav, "EscapeReuses")} feet={run.Body.Bottom}");
                Require(launched >= 0 && hit > launched && returned > hit &&
                    (turn ? !risingRight && again > returned && shifted > again && (int)Get(nav, "EscapeReuses") > 0 :
                        risingRight && again > returned + 2) &&
                    again - returned < 90 && crossed > again && run.NativeRelocations == 0,
                    "a real impact and return changes the next takeoff, or a later terrain edit restores it before expiry");
                var profile = (CompanionProfile)Get(run.Actor, "Profile");
                Require((bool)Call(host, "SetBehavior", profile.Id, new CompanionBehavior
                    { Follow = false, AttackEnabled = false, HealthRecoveryEnabled = false }), "turn off the same Follow command");
                int used = (int)Get(nav, "EscapeReuses");
                for (int i = 0; i < 48; i++) run.Step(1);
                Require((int)Get(nav, "failureCount") == 0 && (int)Get(nav, "EscapeReuses") == used &&
                    (int)Get(nav, "EscapeReads") == 0, "turning Follow off retires attempts without continuing terrain scans");
            }
        }
    }
}
