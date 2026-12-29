using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Fishing
{
    // The human and local companions share one physical world. Only the game
    // thread, between casts, may probe a pond. A reservation is not an effect
    // or a debit: those belong to native ItemCheck and the projectile helper.
    internal static class FishingChum
    {
        private struct Flight
        {
            internal int Left, Right, Y;
            internal uint Tick;
        }

        private static readonly List<Flight> Flights = new List<Flight>();
        private static readonly float[] Slopes = { -.45f, -.8f, -.15f, .25f, .7f, 1.5f, -1.4f, 4f, 12f };
        internal const int FlightLimit = 120;
        internal const int ReadLimit = 65536;
        internal static long Probes { get; private set; }
        internal static long Steps { get; private set; }
        // Runtime generations include the selected character and can restart
        // just one feature. A committed flight belongs to the shared world,
        // including when only companions continue to probe it. Weak identity
        // prevents a failed/disabled module from keeping the old world alive.
        private static WeakReference flightWorld, flightSocket;
        private static int flightMode;
        internal static void Clear()
        {
            Flights.Clear();
            flightWorld=flightSocket=null;
        }

        private static bool ObserveWorld()
        {
            var world=Main.ActiveWorldFileData;
            var socket=Main.netMode==1?Netplay.Connection?.Socket:null;
            if(Main.gameMenu || world==null || Main.netMode==1 && socket==null)return false;
            if(flightMode!=Main.netMode || !ReferenceEquals(flightWorld?.Target,world) ||
                !ReferenceEquals(flightSocket?.Target,socket))
            {
                Clear();
                flightMode=Main.netMode;
                flightWorld=new WeakReference(world);
                if(socket!=null)flightSocket=new WeakReference(socket);
            }
            return true;
        }

        internal static bool TryPlan(Player p, int slot, Point wetCell, out Vector2 aim) =>
            Check(p, slot, wetCell, false, out aim);

        internal static bool TryCommit(Player p, int slot, Point wetCell, out Vector2 aim) =>
            Check(p, slot, wetCell, true, out aim);

        private static bool Check(Player p, int slot, Point cell, bool commit, out Vector2 aim)
        {
            aim = default;
            if (p == null || slot < 0 || slot >= 50 || commit && p.selectedItem != slot ||
                Main.instance?.ChumBucketProjectileHelper == null || Main.projectile == null) return false;
            var item = p.inventory[slot];
            if (item == null || item.type != ItemID.ChumBucket || item.stack <= 0 ||
                item.shoot != ProjectileID.ChumBucket || item.shootSpeed <= 0 || !ObserveWorld()) return false;
            Probes++;
            if (!EmptyPond(cell, out int left, out int right)) return false;
            uint now = Main.GameUpdateCount;
            for (int i = Flights.Count - 1; i >= 0; i--)
            {
                var pending = Flights[i];
                // No receipt or missing network update cannot trigger a replay
                // in this gap. Leave time for flight, settling and two helper
                // buffers. Only a later independent cast can consider it again.
                if (unchecked(now - pending.Tick) >= FlightLimit + 60) Flights.RemoveAt(i);
                else if (pending.Left <= right && pending.Right >= left && Math.Abs(pending.Y - cell.Y) <= 1) return false;
            }
            if (Incoming(left, right, cell.Y)) return false;
            Vector2 origin = p.RotatedRelativePoint(p.MountedCenter);
            int sign = cell.X * 16 + 8 >= origin.X ? 1 : -1;
            foreach (float slope in Slopes)
            {
                var direction = Vector2.Normalize(new Vector2(sign, slope));
                if (!Reaches(origin, direction * item.shootSpeed, left, right, cell.Y)) continue;
                aim = origin + direction * 320;
                if (commit) Flights.Add(new Flight { Left = left, Right = right, Y = cell.Y, Tick = now });
                return true;
            }
            return false;
        }

        // GetFishingPondState scans across the bobber row and down each wet
        // column. Never let a missing section, null tile or exhausted budget
        // masquerade as the dry border of a smaller, empty pond.
        private static bool EmptyPond(Point cell, out int left, out int right)
        {
            left = right = cell.X;
            if (cell.Y <= 1 || cell.Y >= Main.maxTilesY - 10 || left <= 10 || right >= Main.maxTilesX - 10) return false;
            int remaining = ReadLimit;
            while (left > 10)
            {
                if (!Read(left, cell.Y, ref remaining, out bool wet)) return false;
                if (!wet) break;
                left--;
            }
            while (right < Main.maxTilesX - 10)
            {
                if (!Read(right, cell.Y, ref remaining, out bool wet)) return false;
                if (!wet) break;
                right++;
            }
            if (left == right) return false;
            int water = 0;
            bool honey = false;
            for (int x = left; x <= right; x++)
            for (int y = cell.Y; y < Main.maxTilesY - 10; y++)
            {
                if (!Read(x, y, ref remaining, out bool wet)) return false;
                if (!wet) break;
                if (Main.instance.ChumBucketProjectileHelper.GetChumsInLocation(new Point(x, y)) != 0) return false;
                honey |= Main.tile[x,y].honey();
                water++;
            }
            left++; right--;
            return water >= (honey ? 50 : 75);
        }

        private static bool Read(int x, int y, ref int remaining, out bool wet)
        {
            wet = false;
            if (--remaining < 0 || !WorldTileKnowledge.CellKnown(x,y)) return false;
            var tile = Main.tile[x,y];
            if (tile == null) return false;
            wet = tile.liquid > 0 && !WorldGen.SolidTile(x,y);
            return true;
        }

        // The original helper reports last frame. Also respect a manually
        // thrown bucket or a remote projectile already visible on this client.
        private static bool Incoming(int left, int right, int y)
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                var q = Main.projectile[i];
                if (q == null || !q.active || q.type != ProjectileID.ChumBucket || q.timeLeft <= 60 || q.ai[0] >= 10) continue;
                Point spot = q.Center.ToTileCoordinates();
                if (q.wet)
                {
                    if (spot.X >= left && spot.X <= right && Math.Abs(spot.Y - y) <= 1) return true;
                }
                else if (spot.X >= left - 24 && spot.X <= right + 24 && spot.Y <= y + 2 &&
                    (q.velocity.Y < 0 || q.velocity.X != 0 || q.velocity.Y > 0)) return true;
            }
            return false;
        }

        // AI_163_Chum in air. Reject a swept 12px body touching terrain or
        // another surface. Require wet columns below the entire possible
        // settling path: X damping .9, helper location Center + (0,16).
        private static bool Reaches(Vector2 center, Vector2 velocity, int left, int right, int y)
        {
            for (int step = 0; step < FlightLimit; step++)
            {
                Steps++;
                if (velocity.Y == 0) velocity.X *= .95f;
                velocity.X *= .98f;
                velocity.Y = Math.Min(15.9f, velocity.Y + .3f);
                Vector2 next = center + velocity;
                int x0 = (int)(Math.Min(center.X, next.X) - 7) / 16, x1 = (int)(Math.Max(center.X, next.X) + 7) / 16;
                int y0 = (int)(Math.Min(center.Y, next.Y) - 7) / 16, y1 = (int)(Math.Max(center.Y, next.Y) + 7) / 16;
                if (!WorldTileKnowledge.RegionKnown(x0,y0,x1+1,y1+1) || y0 > y) return false;
                bool contact = false;
                for (int x = x0; x <= x1; x++)
                for (int j = y0; j <= y1; j++)
                {
                    var tile = Main.tile[x,j];
                    if (tile == null || tile.nactive() && Main.tileSolid[tile.type]) return false;
                    if (tile.liquid == 0 || next.Y + 3 < (j+1)*16 - tile.liquid/16) continue;
                    if (j < y || tile.shimmer()) return false;
                    contact = true;
                }
                if (contact)
                {
                    if (velocity.Y < 0) return false;
                    float end = next.X + velocity.X * 10;
                    int from = (int)(Math.Min(center.X,end)-8)/16, to = (int)(Math.Max(center.X,end)+8)/16;
                    if (from < left || to > right || !WorldTileKnowledge.RegionKnown(from,y-1,to+1,y+2)) return false;
                    for (int x = from; x <= to; x++)
                    {
                        var air = Main.tile[x,y-1];
                        var surface = Main.tile[x,y];
                        var below = Main.tile[x,y+1];
                        if (air == null || air.liquid != 0 || surface == null || surface.liquid == 0 || surface.shimmer() ||
                            below == null || below.liquid == 0 || WorldGen.SolidTile(x,y+1)) return false;
                    }
                    return true;
                }
                center = next;
            }
            return false;
        }
    }
}
