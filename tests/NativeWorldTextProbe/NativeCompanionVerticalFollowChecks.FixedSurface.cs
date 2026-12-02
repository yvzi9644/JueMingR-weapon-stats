using System;
using System.Collections.Generic;
using JueMingR.Features.MapMarkers;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private static void MarkerFloorAndUfoDoorway(object context, object host, object profiles, Player human, bool mounted, float markerDepth = 0f)
        {
            const int floor = 91, entrance = 74;
            float floorY = floor * 16, opening = entrance * 16;
            var goal = new Vector2(83 * 16 + 5.25f, floorY);
            var start = new Vector2(70 * 16 + 8, floorY - (mounted ? 19 : 0));
            using (var run = new NativeFollowWorld(context, host, profiles, human,
                mounted ? "ufodoor" : markerDepth == 4f ? "surface-exact" : "surface-fraction", start, goal, () =>
                {
                    Fill(62, 92, floor, TileID.Stone);
                    Fill(entrance, 91, floor - 4, TileID.Stone); // 48 pixels: body fits, UFO does not.
                }))
            {
                var body = run.Body;
                if (mounted)
                {
                    body.miscEquips[3] = new Item(ItemID.CosmicCarKey);
                    body.mount.SetMount(MountID.UFO, body);
                    body.Bottom = start;
                    Require(body.mount.Type == MountID.UFO && body.height > 48 && body.Right.X < opening &&
                        !Collision.SolidCollision(body.position, body.width, body.height),
                        "the actual UFO starts safely hovering outside an opening that excludes its physical height");
                }
                var marker = new MarkerRecord(Guid.NewGuid().ToString("N"), goal.X / 16, (goal.Y + markerDepth) / 16, 8, "地表落脚标记");
                var previous = Get(host, "TaskMarkers");
                Set(host, "TaskMarkers", (Func<IReadOnlyList<MarkerRecord>>)(() => new[] { marker }));
                try
                {
                    var profile = (CompanionProfile)Get(run.Actor, "Profile");
                    var identity = new CompanionTaskIdentity(profile.OwnerId, profile.Id, (long)Get(host, "session"),
                        (long)Get(run.Actor, "Generation"), profile.DataEpoch);
                    var step = new CompanionTaskStep("move_to", new Dictionary<string, object>
                    {
                        ["destination"] = "marker", ["reference"] = "marker:" + marker.Id
                    });
                    var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", identity, "前往连续地图标记",
                        new[] { step }, Call(host, "CaptureTaskSendAnchor", human), Guid.NewGuid());
                    Require(task.State == "accepted", "the continuous fractional map marker enters the fixed travel chain");
                    int down = -1, support = -1, dismount = -1, enter = -1, stable = 0, done = -1;
                    bool clear = true;
                    string state = task.State;
                    for (int frame = 0; frame < 500 && done < 0; frame++)
                    {
                        run.Step();
                        bool floorContact = OnFloor(body, floor) &&
                            Collision.TileCollision(body.position, new Vector2(0, 1), body.width, body.height, false, false).Y < .1f;
                        clear &= !Collision.SolidCollision(body.position, body.width, body.height);
                        if (down < 0 && body.controlDown) down = frame;
                        if (support < 0 && floorContact) support = frame;
                        if (mounted && dismount < 0 && !body.mount.Active) dismount = frame;
                        if (enter < 0 && body.Left.X >= opening) enter = frame;
                        bool receives = floorContact && body.Left.X <= goal.X && body.Right.X >= goal.X &&
                            Math.Abs(body.velocity.X) <= .5f && Math.Abs(body.velocity.Y) <= .5f;
                        stable = receives ? stable + 1 : 0;
                        state = R5MoveState(host, run.Actor, task);
                        if (state == "succeeded") done = frame;
                        if (frame == 0 || frame == down || frame == support || frame == dismount ||
                            frame == enter || frame == done || frame % 120 == 119)
                            Console.WriteLine($"FIXED SURFACE mounted={mounted} depth={markerDepth} frame={frame} feet={body.Bottom}/{body.velocity} " +
                                $"height={body.height} down={body.controlDown} support={floorContact} state={state} act={RouteStep(run.Actor)}");
                        if (state == "failed" || state == "cancelled") break;
                    }
                    Console.WriteLine($"FIXED SURFACE mounted={mounted} depth={markerDepth} down={down} support={support} dismount={dismount} " +
                        $"enter={enter} done={done} stable={stable} clear={clear} relocations={run.NativeRelocations} final={state}");
                    Require(clear && done >= 0 && enter >= 0 && done > enter && stable >= 12 && run.NativeRelocations == 0 &&
                        (!mounted || down >= 0 && support >= down && dismount > support && enter > dismount),
                        "the marker resolves its own surface, and the UFO descends and legally dismounts outside before the body walks in");
                }
                finally { Set(host, "TaskMarkers", previous); }
            }
        }
    }
}
