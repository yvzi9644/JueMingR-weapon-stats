using System;
using System.Collections;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void R6RestoreBlockedInlet(object context, object host, object profiles, Player human)
        {
            const int floor = 95, wall = 82;
            var start = new Vector2(74 * 16 + 8, floor * 16);
            var goal = new Vector2(91 * 16 + 8, floor * 16);
            using (var run = new NativeFollowWorld(context, host, profiles, human, "r6-edited-inlet", start, goal, () =>
            {
                Fill(55, 116, floor, TileID.Stone);
                for (int y = 45; y < floor; y++) Fill(wall, wall, y, TileID.Stone);
            }))
            {
                var body = run.Body;
                int observed = -1, edit = -1, crossed = -1, stable = 0;
                bool graphRetired = false, directRetired = false, reopened = false;
                for (int frame = 0; frame < 360 && stable < 12; frame++)
                {
                    if (observed >= 0 && frame == observed + 4)
                    {
                        // An actual edit changes only the front inlet.
                        for (int y = 92; y < floor; y++) WorldGen.KillTile(wall, y, noItem: true);
                        Require(!Main.tile[wall, floor - 1].active(), "the original edit opens the foot and shoulder aperture");
                        edit = frame;
                    }
                    run.Step();
                    // The route worker no longer owns a persistent inlet list.
                    // Prove the blocked opening on the actual body and a fresh
                    // full-size route query before editing the three front tiles.
                    if (observed < 0 && body.Right.X <= wall * 16 && body.Right.X >= (wall - 1) * 16 &&
                        OnFloor(body, floor))
                    {
                        var query = SearchNative(run.Actor, body, body.Bottom, goal);
                        graphRetired = Get(query, "Status").ToString() != "Reached";
                        directRetired = Collision.TileCollision(body.position, new Vector2(16, 0), body.width, body.height).X < 16;
                        if (graphRetired && directRetired) observed = frame;
                        Console.WriteLine($"R6 blocked inlet frame={frame} feet={body.Bottom} graph={Get(query, "Status")} local={directRetired}");
                    }
                    if (edit == frame)
                    {
                        var query = SearchNative(run.Actor, body, body.Bottom, goal);
                        reopened = Get(query, "Status").ToString() == "Reached" &&
                            Collision.TileCollision(body.position, new Vector2(16, 0), body.width, body.height).X == 16;
                    }
                    if (crossed < 0 && body.Left.X >= (wall + 1) * 16f) crossed = frame;
                    bool received = OnFloor(body, floor) && body.Left.X >= (wall + 1) * 16f &&
                        Math.Abs(body.Bottom.X - goal.X) <= OrdinaryFollowSpacing;
                    stable = received ? stable + 1 : 0;
                }
                Console.WriteLine($"R6 blocked inlet native x={body.Bottom.X:F2} observed={observed} graph={graphRetired} " +
                    $"local={directRetired} edit={edit} reopened={reopened} crossed={crossed} stable={stable} relocations={run.NativeRelocations}");
                Require(observed >= 0 && graphRetired && directRetired && edit > observed && reopened && crossed > edit &&
                    stable == 12 && run.NativeRelocations == 0,
                    "the same actual front collision limits graph and local candidates, and the native edit restores the physical inlet");
            }
        }

        private static void R6NarrowMoveTo(object context, object host, object profiles, Player human, bool sealedRoom, bool mirror)
        {
            NarrowMoveTo(context, host, profiles, human, sealedRoom, mirror, interrupt: false);
            if (sealedRoom && !mirror) NarrowMoveTo(context, host, profiles, human, true, false, interrupt: true);
        }

        private static void NarrowMoveTo(object context, object host, object profiles, Player human,
            bool sealedRoom, bool mirror, bool interrupt)
        {
            const int floor = 95;
            float MapX(float x) => mirror ? 2720f - x : x;
            int Column(int x) => mirror ? 169 - x : x;
            float left = Math.Min(MapX(1280f), MapX(1312f));
            float right = Math.Max(MapX(1280f), MapX(1312f));
            Vector2 anchor = new Vector2(MapX(1296f), floor * 16f);
            Vector2 outside = new Vector2(MapX(interrupt ? 1368f : 1352f), floor * 16f);
            void Terrain()
            {
                Fill(54, 111, floor, TileID.Stone);
                for (int y = sealedRoom ? 88 : 92; y < floor; y++)
                {
                    Fill(Column(79), Column(79), y, TileID.Stone);
                    Fill(Column(82), Column(82), y, TileID.Stone);
                    if (interrupt) Fill(83, 83, y, TileID.Stone);
                }
                if (sealedRoom) Fill(Math.Min(Column(79), Column(82)), Math.Max(Column(79), Column(82)), 87, TileID.Stone);
            }
            bool OnOriginalStand(Player body) => body.Left.X >= left - .02f && body.Right.X <= right + .02f &&
                Math.Abs(body.Bottom.X - anchor.X) <= 6f && OnFloor(body, floor) &&
                !Collision.SolidCollision(body.position, body.width, body.height) &&
                Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .5f &&
                Math.Abs(body.velocity.X) <= .5f && Math.Abs(body.velocity.Y) <= .5f;
            if (!sealedRoom)
            {
                using (var hand = new NativeFollowWorld(context, host, profiles, human,
                    "r6-manual-" + mirror, outside, outside, Terrain))
                {
                    hand.Recall();
                    int manual = -1;
                    for (int frame = 0; frame < 200 && manual < 0; frame++)
                    {
                        int axis = frame < 8 ? 0 : NativeAxisTo(human, anchor.X);
                        hand.Step(axis, jump: frame < 18);
                        if (OnOriginalStand(human)) manual = frame;
                    }
                    Console.WriteLine($"R6 narrow manual mirror={mirror} arrived={manual} feet={human.Bottom}/{human.velocity}");
                    Require(manual >= 0 && hand.NativeRelocations == 0,
                        "a normal original body can use the open upper rim to reach the actual sub-tile anchor");
                }
            }
            using (var run = new NativeFollowWorld(context, host, profiles, human,
                interrupt ? "r6-interrupt" : $"r6-stand-{sealedRoom}-{mirror}", outside, anchor, Terrain))
            {
                var body = run.Body;
                Require(body.width == 20 && body.height == 42 && human.Left.X >= left && human.Right.X <= right,
                    "the actual frozen here fits normally between the two walls at its original half-tile offset");
                var navigator = Navigator(run.Actor);
                var task = R5SubmitMove(host, run.Actor, human);
                Vector2 ownerExit = new Vector2(MapX(1376f), floor * 16f);
                int ownerSlot = human.selectedItem;
                var ownerItem = human.inventory[ownerSlot];
                int stable = 0, falseSuccess = -1, firstAccepted = -1, crossed = -1, ownerRod = -1;
                Vector2? chosen = null;
                int firstLimit = -1, noGoal = -1, resumedLimit = -1;
                string state = null, previousState = null;
                try
                {
                    human.inventory[ownerSlot] = new Item(ItemID.RodOfHarmony);
                    human.itemAnimation = human.itemTime = 0;
                    for (int frame = 0; frame < 1050; frame++)
                    {
                        Vector2? aim = frame >= 4 && frame <= 8 && run.NativeRelocations == 0 ? ownerExit : (Vector2?)null;
                        run.Step(rodTarget: aim);
                        if (ownerRod < 0 && run.NativeRelocations == 1 && Math.Abs(human.Bottom.X - ownerExit.X) <= 4f) ownerRod = frame;
                        state = R5MoveState(host, run.Actor, task);
                        bool onAnchor = OnOriginalStand(body);
                        stable = onAnchor ? Math.Min(12, stable + 1) : 0;
                        var travel = GetOptional(run.Actor, "TaskTravel");
                        if (interrupt)
                        {
                            // Change only terrain. Exercise actual captures, worker,
                            // polling and task consumption, including the gap between
                            // two limited replies. Never write navigator state.
                            int revision = (int)Get(navigator, "revision");
                            var query = Get(navigator, "QueryStatus").ToString();
                            if (firstLimit < 0 && travel != null && GetOptional(travel, "LimitedRevision") is int observed)
                            {
                                firstLimit = observed;
                                for (int row = floor - 4; row < floor; ++row) Fill(80, 81, row, TileID.Stone);
                                Require(Get(SearchNative(run.Actor, body, body.Bottom, anchor), "Status").ToString() == "NoGoal",
                                    "the obstructed snapshot has no admissible stand");
                            }
                            else if (firstLimit >= 0 && noGoal < 0 && revision > firstLimit && query != "PendingBudget")
                            {
                                Require(revision == firstLimit + 1 && query == "Idle" && travel != null && state != "failed",
                                    "the intermediate NoGoal cannot inherit the old region limit");
                                noGoal = revision;
                                for (int row = floor - 4; row < floor; ++row)
                                    for (int col = 80; col <= 81; ++col) Main.tile[col, row].active(false);
                            }
                            else if (noGoal >= 0 && resumedLimit < 0 && revision > noGoal && query == "NeedsMoreRegion")
                            {
                                Require(revision == noGoal + 1 && state != "failed" && travel != null,
                                    "the first new limit starts a new sequence after NoGoal");
                                resumedLimit = revision;
                            }
                            if (state == "failed")
                            {
                                Console.WriteLine($"R6 region interruption first={firstLimit} noGoal={noGoal} resumed={resumedLimit} failed={revision}");
                                Require(resumedLimit > noGoal && noGoal > firstLimit && firstLimit >= 0 && revision > resumedLimit,
                                    "two fresh consecutive limits are required after NoGoal");
                            }
                        }
                        if (travel != null && !chosen.HasValue) chosen = (Vector2)Get(travel, "Feet");
                        if (crossed < 0 && body.Left.X >= left - .02f && body.Right.X <= right + .02f) crossed = frame;
                        if (state == "succeeded" && firstAccepted < 0)
                        {
                            firstAccepted = frame;
                            if (stable < 12) falseSuccess = frame;
                        }
                        if (state != previousState || frame == 0 || frame == crossed || frame == ownerRod ||
                            frame == 160 || frame == 480 || !sealedRoom && frame >= 72 && frame <= 110 && (frame & 1) == 0)
                            Console.WriteLine($"R6 narrow sealed={sealedRoom} mirror={mirror} t={frame} anchor={anchor} " +
                                $"candidate={chosen} body={body.Bottom}/{body.velocity} originalStand={onAnchor} " +
                                $"keys={body.controlLeft}/{body.controlRight}/{body.controlDown} state={state} " +
                                $"{RouteStep(run.Actor)} {RouteTrace(navigator)}");
                        previousState = state;
                        if (falseSuccess >= 0 || firstAccepted >= 0 && stable >= 12 || sealedRoom && state == "failed") break;
                    }
                }
                finally
                {
                    human.inventory[ownerSlot] = ownerItem;
                    int chaos = human.FindBuffIndex(BuffID.ChaosState);
                    if (chaos >= 0) human.DelBuff(chaos);
                }
                Console.WriteLine($"R6 narrow sealed={sealedRoom} mirror={mirror} candidate={chosen} crossed={crossed} " +
                    $"ownerRod={ownerRod} owner={human.Bottom} succeeded={firstAccepted} falseSuccess={falseSuccess} " +
                    $"stable={stable} state={state} relocations={run.NativeRelocations}");
                Require(run.NativeRelocations == 1 && ownerRod >= 0 && falseSuccess < 0 &&
                    (sealedRoom ? firstAccepted < 0 && crossed < 0 && state == "failed" :
                    firstAccepted >= 0 && crossed >= 0 && stable >= 12),
                    "the normal MoveTo operation proves current native support on the original narrow side, while a closed side cannot borrow an outside stand");
                if (!sealedRoom && !mirror)
                {
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    Require((int)Call(host, "EffectiveFollow", profile) == 1,
                        "a finished move with no standby request returns the saved Follow immediately");
                    int resumed = -1;
                    for (int frame = 0; frame < 280 && resumed < 0; frame++)
                    {
                        run.Step();
                        if (body.Left.X >= right && OnFloor(body, floor) &&
                            Math.Abs(body.Bottom.X - human.Bottom.X) <= OrdinaryFollowSpacing) resumed = frame;
                    }
                    Console.WriteLine($"R6 finished bare MoveTo resumedFollow={resumed} feet={body.Bottom} " +
                        $"owner={human.Bottom} relocations={run.NativeRelocations}");
                    Require(resumed >= 0 && run.NativeRelocations == 1 && R5MoveState(host, run.Actor, task) == "succeeded",
                        "ordinary Follow returns to the moved owner after the fixed arrival without replacing the original receipt");
                }
            }
        }
    }
}
