using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        private enum FlightSource { Player, Riding, Equipped, Inventory }
        private enum FlightLanding { Interior, NearLip, FarLipLeft }

        // Same takeoff point, deck, equipment and native movement for all
        // sources. The local player's controls are independent of
        // navigation. Height alone is not progress if the body falls back
        // under the ledge before its trailing edge clears the lip.
        private static void FiniteFlight(object context, object host, object profiles, Player human,
            int item, int rise, FlightSource source, bool roof = false, FlightLanding landing = FlightLanding.Interior)
        {
            const int floor = 95, lip = 69;
            int top = floor - rise;
            bool native = source == FlightSource.Player;
            bool edge = landing != FlightLanding.Interior, left = landing == FlightLanding.FarLipLeft;
            var start = new Vector2(RoomX(left ? lip + 9 : edge ? lip - 2 : 60), floor * 16);
            var goal = new Vector2(RoomX(edge ? lip : 80), top * 16);
            var equipment = new Item(item);
            int id = equipment.mountType;
            string name = edge ? $"lip-{id}-{rise}-{(int)source}-{(int)landing}" : $"lift-{id}-{rise}-{(int)source}-{roof}";
            using (var run = new NativeFollowWorld(context, host, profiles, human, name, start, start, () =>
                {
                    PlaceFixtureStrip(40, 116, floor, TileID.Stone);
                    PlaceFixtureStrip(left ? 40 : lip, left ? lip : 108, top, TileID.Stone);
                    if (roof) PlaceFixtureStrip(40, 108, top - 9, TileID.Stone);
                }))
            {
                if (native) run.Recall();
                var body = native ? human : run.Body;
                if (source == FlightSource.Inventory) body.inventory[20] = equipment;
                else if (!native) body.miscEquips[3] = equipment;
                // This mount borrows the wearer's wings. Starting the
                // very first jump before a native grounded update leaves
                // its flight reserve empty even with wings equipped.
                if (id == MountID.Velociraptor) body.armor[3] = new Item(ItemID.AngelWings);
                for (int i = 0; i < 12; ++i) run.Step();
                if (!native) human.Bottom = goal;
                if (native || source == FlightSource.Riding)
                {
                    body.mount.SetMount(id, body);
                    body.Bottom = start;
                }
                var power = typeof(Mount).GetField("_flyTime", ReflectionMembers);
                int first = -1, lift = 0, spent = 0, over = -1, landed = -1, stable = 0, reserve = -1;
                var nav = native ? null : Navigator(run.Actor);
                int peakCells = 0;
                bool pass = false, clear = true;
                float highest = start.Y;
                for (int tick = 0; tick < 480 && stable < 20; ++tick)
                {
                    // The player accelerates toward the ledge while rising,
                    // then releases thrust and brakes over the landing.
                    pass |= body.Bottom.X >= RoomX(72);
                    int direction = !pass ? 1 : body.Bottom.X < goal.X - 15 && body.velocity.X < 1 ? 1 :
                        body.Bottom.X >= goal.X - 50 && body.velocity.X > .5f ? -1 : 0;
                    // From two tiles away the player rises clear of the
                    // underside before moving right, then releases Jump.
                    if (native && edge)
                    {
                        pass |= body.Bottom.X >= RoomX(lip + 1);
                        direction = !pass ? (body.Bottom.Y < goal.Y ? 1 : 0) :
                            body.Bottom.X > goal.X + 24 && body.velocity.X > -1 ? -1 : body.velocity.X < -.2f ? 1 : 0;
                    }
                    int before = body.mount.Active ? (int)power.GetValue(body.mount) : 0;
                    run.Step(native ? direction : 0, jump: native && !pass && tick > 0);
                    if (!native) peakCells = Math.Max(peakCells, (int)Get(nav, "TransportCells"));
                    // The player holds Jump to demonstrate a reachable
                    // passage. The follower must also avoid hitting the
                    // underside instead of relying on it to stop ascent.
                    if (roof) clear &= native ? body.Top.Y >= (top - 8) * 16 - .01f : body.Top.Y > (top - 8) * 16 + .01f;
                    if (body.mount.Active && body.mount.Type == id)
                    {
                        if (first < 0) first = tick;
                        if ((body.controlJump || body.controlUp) && body.velocity.Y < 0) lift++;
                        int remaining = (int)power.GetValue(body.mount);
                        // ItemCheck may attach the mount after the ground
                        // reset. A second try can hide an empty first jump.
                        if (reserve < 0 && body.velocity.Y < 0) reserve = Math.Max(before, remaining);
                        spent += Math.Max(0, before - remaining);
                    }
                    highest = Math.Min(highest, body.Bottom.Y);
                    // At the first tile even a few pixels can provide real
                    // support. Mere contact with its side never qualifies.
                    bool supportedX = left ? body.Left.X < (lip + 1) * 16 : body.Right.X > lip * 16;
                    bool grounded = supportedX && OnFloor(body, top) && Math.Abs(body.velocity.Y) <= .01f;
                    if (over < 0 && (edge ? supportedX : body.Left.X >= lip * 16) && body.Bottom.Y <= goal.Y) over = tick;
                    if (landed < 0 && over >= 0 && grounded) landed = tick;
                    stable = grounded && Math.Abs(body.Bottom.X - goal.X) <= OrdinaryFollowSpacing &&
                        Math.Abs(body.velocity.X) <= .01f ? stable + 1 : 0;
                }
                Console.WriteLine($"NAV finite mount={id} rise={rise} source={source} roof={roof} landing={landing} first={first} " +
                    $"lift={lift} reserve={reserve} spent={spent} above={goal.Y - highest:F1} over={over} landed={landed} " +
                    $"stable={stable} clear={clear} cells={peakCells} feet={body.Bottom} teleports={run.NativeRelocations}");
                Require(first >= 0 && lift > 0 && reserve > 0 && spent > 0 && over > first && landed >= over && stable >= 20 && clear &&
                    peakCells <= 320 &&
                    !body.dead && run.NativeRelocations == 0 && (native || !body.mount.Active),
                    "finite flight must consume real power, clear the ledge and settle on it: " + name);
            }
        }
    }
}
