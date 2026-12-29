using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // A 20px rider centred one tile beyond the lip still clips its
        // underside by 2px. Stepping away is legal on the lower floor.
        // The owner stays on the first tile, never moving to help the AI.
        private static void FlightTakeoff(object context, object host, object profiles, Player human,
            int item, FlightSource source, bool inset = false, bool mirror = false, bool blocked = false, bool restricted = false)
        {
            const int floor = 95, top = 87, lip = 69;
            bool native = source == FlightSource.Player, hover = item == ItemID.WitchBroom;
            var start = new Vector2(RoomX(inset || mirror ? lip + 1 : lip - 1), floor * 16);
            var goal = new Vector2(RoomX(lip), top * 16);
            var equipment = new Item(item);
            int id = equipment.mountType;
            string name = $"off-{id}-{(int)source}-{(mirror ? 1 : inset ? 2 : blocked ? 3 : restricted ? 4 : 0)}";
            var current = restricted ? NavigationType(host.GetType().Assembly, "CompanionZones").GetField("current", ReflectionMembers) : null;
            var original = current?.GetValue(null);
            try
            {
                using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, start, () =>
                    {
                        PlaceFixtureStrip(40, 116, floor, TileID.Stone);
                        PlaceFixtureStrip(mirror || blocked ? 40 : lip, mirror ? lip : 108, top, TileID.Stone);
                    }))
                {
                    if (native) run.Recall();
                    var body = native ? human : run.Body;
                    if (!native) body.miscEquips[3] = equipment;
                    for (int i = 0; i < 12; ++i) run.Step();
                    if (!native) human.Bottom = goal;
                    if (source != FlightSource.Equipped)
                    {
                        body.mount.SetMount(id, body);
                        body.Bottom = start;
                    }
                    if (restricted) PublishZone(host, 40, 40, lip - 1, top, "Move");
                    var map = current?.GetValue(null);
                    var nav = native ? null : Navigator(run.Actor);
                    bool backed = false, ready = false, pass = false;
                    int clear = -1, raised = -1, landed = -1, stable = 0, peak = 0, exitPeak = 0, entered = -1;
                    float farthest = 0;
                    for (int tick = 0; tick < 420 && !body.dead && stable < 20; ++tick)
                    {
                        if (native)
                        {
                            // Use only native keys to step away, brake,
                            // clear the roof and return to the first tile.
                            backed |= body.Bottom.X <= RoomX(lip - 2);
                            ready |= backed && Math.Abs(body.velocity.X) < .01f;
                            pass |= ready && body.Bottom.X >= RoomX(lip + 1);
                            int direction = !backed ? -1 : !ready ? 0 : !pass ? (body.Bottom.Y < goal.Y ? 1 : 0) :
                                body.Bottom.X > goal.X + 24 && body.velocity.X > -1 ? -1 : body.velocity.X < -.2f ? 1 : 0;
                            run.Step(direction, jump: ready && !pass && !hover, up: ready && !pass && hover,
                                down: hover && pass && body.Bottom.Y < goal.Y - 1);
                        }
                        else
                        {
                            run.Step();
                            peak = Math.Max(peak, (int)Get(nav, "TransportCells"));
                            exitPeak = Math.Max(exitPeak, (int)Get(nav, "ExitCells"));
                        }
                        if (restricted)
                        {
                            Require(ReferenceEquals(map, current.GetValue(null)), "retain the restriction over the launch opening");
                            if (entered < 0 && body.Left.X < lip * 16 && body.Right.X > 40 * 16 &&
                                body.Top.Y < (top + 1) * 16 && body.Bottom.Y > 40 * 16) entered = tick;
                        }
                        bool outside = mirror ? body.Left.X >= (lip + 1) * 16 : body.Right.X <= lip * 16;
                        farthest = Math.Max(farthest, (mirror ? 1 : -1) * (body.Bottom.X - start.X));
                        if (outside && clear < 0) clear = tick;
                        if (raised < 0 && body.Bottom.Y <= goal.Y && body.mount.Active && body.mount.Type == id) raised = tick;
                        bool supported = !outside && OnFloor(body, top) && Math.Abs(body.velocity.Y) <= .01f && (native || !body.mount.Active);
                        if (supported && landed < 0) landed = tick;
                        stable = supported && Math.Abs(body.Bottom.X - goal.X) <= OrdinaryFollowSpacing &&
                            Math.Abs(body.velocity.X) <= .01f ? stable + 1 : 0;
                    }
                    Console.WriteLine($"NAV flight takeoff {name} clear={clear} raised={raised} landed={landed} stable={stable} " +
                        $"cells={peak} exits={exitPeak} retreat={farthest:F2} entered={entered} feet={body.Bottom} teleports={run.NativeRelocations}");
                    Require(!body.dead && run.NativeRelocations == 0 && entered < 0 && exitPeak <= 512 && peak <= 320 &&
                        (blocked || restricted ? raised < 0 && landed < 0 :
                            clear >= 0 && raised > clear && landed >= raised && stable == 20),
                        "take off outside the overhang only through an open, legal strip: " + name);
                }
            }
            finally { current?.SetValue(null, original); }
        }
    }
}
