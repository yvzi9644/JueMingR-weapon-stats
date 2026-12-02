using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal static class CompanionMobilityWiring
    {
        private const int CircuitLimit = 192;
        private static readonly Point[] neighbors = { new Point(-1, 0), new Point(1, 0), new Point(0, -1), new Point(0, 1) };
        [ThreadStatic] private static Circuit scratch;

        private sealed class Circuit
        {
            internal readonly HashSet<Point> Visited = new HashSet<Point>();
            internal readonly Point[] Pending = new Point[CircuitLimit];
        }

        // The shared world retains relevant switch positions independently
        // of chunk eviction. A bounded circuit probe is independent of the
        // body that found it and actual switch use always rereads the circuit.
        internal sealed class Witnesses
        {
            private const int Capacity = 128;
            private readonly List<Point> switches = new List<Point>();
            private readonly HashSet<Point> known = new HashSet<Point>();
            private readonly Dictionary<Point, (Point First, Point Second)> circuits =
                new Dictionary<Point, (Point, Point)>();
            private int replace, probe;

            internal void Clear()
            {
                switches.Clear();
                known.Clear();
                circuits.Clear();
                replace = probe = 0;
            }

            internal void Observe(Point point)
            {
                if (!known.Add(point)) return;
                if (switches.Count < Capacity) switches.Add(point);
                else
                {
                    known.Remove(switches[replace]);
                    circuits.Remove(switches[replace]);
                    switches[replace] = point;
                    replace = (replace + 1) % Capacity;
                }
            }

            internal void Probe(NavigationBudget budget)
            {
                if (switches.Count == 0 || !budget.TryTiles(CircuitLimit * 5 + 20)) return;
                var trigger = switches[probe % switches.Count];
                probe = (probe + 1) % switches.Count;
                if (TryPads(trigger, out var first, out var second)) circuits[trigger] = (first, second);
                else circuits.Remove(trigger);
            }

            internal void Read(Player body, List<NavigationTransition> links)
            {
                foreach (var entry in circuits)
                {
                    Offer(body, entry.Key, entry.Value.First, entry.Value.Second, links);
                    Offer(body, entry.Key, entry.Value.Second, entry.Value.First, links);
                }
            }
        }

        // This is the small, dedicated pressure-independent circuit that we
        // can prove from loaded vanilla tiles. Other devices may have arbitrary
        // effects, including triggering another net, and are not traversable.
        internal static bool TryDestination(Player body, Point trigger, out Vector2 destination)
        {
            destination = Vector2.Zero;
            if (!body.IsInTileInteractionRange(trigger.X, trigger.Y, TileReachCheckSettings.Simple) ||
                !TryPads(trigger, out var first, out var second)) return false;

            var box1 = new Rectangle(first.X * 16, first.Y * 16 - 48, 48, 48);
            var box2 = new Rectangle(second.X * 16, second.Y * 16 - 48, 48, 48);
            bool fromFirst = Touches(box1, body.Hitbox);
            if (fromFirst == Touches(box2, body.Hitbox)) return false;
            // A wire pulse travels through both pads and moves their occupants.
            // Don't select a route that would send a bystander the other way.
            foreach (var player in Main.player)
                if (player != null && player.active && !player.dead && !ReferenceEquals(player, body) &&
                    (Touches(box1, player.Hitbox) || Touches(box2, player.Hitbox))) return false;
            foreach (var npc in Main.npc)
                if (npc != null && npc.active && npc.lifeMax > 5 && !npc.boss && !npc.noTileCollide && !NPCID.Sets.TeleportationImmune[npc.type] &&
                    (Touches(box1, npc.Hitbox) || Touches(box2, npc.Hitbox))) return false;

            var delta = new Vector2((second.X - first.X) * 16, (second.Y - first.Y) * 16);
            destination = body.position + (fromFirst ? delta : -delta);
            return CompanionMobilityGeometry.ClearBody(destination, body.width, body.height);
        }

        private static bool TryPads(Point trigger, out Point first, out Point second)
        {
            first = second = default;
            if (!CompanionMobilityGeometry.Known(trigger.X, trigger.Y)) return false;
            var start = Main.tile[trigger.X, trigger.Y];
            if (!start.nactive() || start.type != TileID.Switches || start.actuator()) return false;
            int color = Wires(start);
            if (color != 1 && color != 2 && color != 4 && color != 8) return false;

            var circuit = scratch ?? (scratch = new Circuit());
            var visited = circuit.Visited;
            var pending = circuit.Pending;
            visited.Clear();
            visited.Add(trigger);
            pending[0] = trigger;
            int end = 1, pads = 0;
            for (int next = 0; next < end; next++)
            {
                Point point = pending[next];
                var tile = Main.tile[point.X, point.Y];
                if (Wires(tile) != color || tile.actuator() || tile.inActive()) return false;
                if (point != trigger && tile.active())
                {
                    if (tile.type != TileID.Teleporter || tile.halfBrick() || tile.frameX < 0 || tile.frameX > 36 ||
                        tile.wall == 87 && point.Y > Main.worldSurface && !NPC.downedPlantBoss) return false;
                    var origin = new Point(point.X - tile.frameX / 18, point.Y);
                    if (pads == 0) { first = origin; pads++; }
                    else if (origin != first && pads == 1) { second = origin; pads++; }
                    else if (origin != first && origin != second) return false;
                }

                foreach (var offset in neighbors)
                {
                    var candidate = new Point(point.X + offset.X, point.Y + offset.Y);
                    if (visited.Contains(candidate)) continue;
                    if (!CompanionMobilityGeometry.Known(candidate.X, candidate.Y)) return false;
                    if ((Wires(Main.tile[candidate.X, candidate.Y]) & color) == 0) continue;
                    if (end == pending.Length) return false;
                    visited.Add(candidate);
                    pending[end++] = candidate;
                }
            }

            return pads == 2 && Pad(first) && Pad(second) && (Math.Abs(first.X - second.X) >= 3 || Math.Abs(first.Y - second.Y) >= 3);
        }

        private static bool Pad(Point point)
        {
            for (int segment = 0; segment < 3; segment++)
            {
                int x = point.X + segment;
                if (!CompanionMobilityGeometry.Known(x, point.Y)) return false;
                var tile = Main.tile[x, point.Y];
                if (!tile.nactive() || tile.type != TileID.Teleporter || tile.frameX != segment * 18 || tile.halfBrick() || tile.actuator()) return false;
            }
            return true;
        }

        private static bool Touches(Rectangle pad, Rectangle body)
        {
            var union = Rectangle.Union(pad, body);
            return union.Width <= pad.Width + body.Width && union.Height <= pad.Height + body.Height;
        }

        private static int Wires(Tile tile) => (tile.wire() ? 1 : 0) | (tile.wire2() ? 2 : 0) |
            (tile.wire3() ? 4 : 0) | (tile.wire4() ? 8 : 0);

        internal static void ReadLinks(Player body, Vector2 targetFeet, NavigationWorld world,
            NavigationBudget budget, List<NavigationTransition> links)
        {
            if (body.gravDir < 0 || body.mount.Cart) return;
            TileReachCheckSettings.Simple.GetTileRegion(body, out int left, out int top, out int right, out int bottom);
            var target = targetFeet.ToTileCoordinates();
            int yLimit = bottom - top + 5, xLimit = right - left + 13;
            for (int y = 0; y < yLimit; y++)
                for (int x = 0; x < xLimit; x++)
                {
                    if (!budget.TryTiles(2)) break;
                    ObserveSwitch(world.Wiring, left - 6 + x, top - 2 + y);
                    ObserveSwitch(world.Wiring, target.X - xLimit / 2 + x, target.Y - yLimit / 2 + y);
                }
            world.Wiring.Probe(budget);
            world.Wiring.Read(body, links);
        }

        private static void ObserveSwitch(Witnesses witnesses, int x, int y)
        {
            if (!CompanionMobilityGeometry.Known(x, y)) return;
            var tile = Main.tile[x, y];
            if (tile.nactive() && tile.type == TileID.Switches) witnesses.Observe(new Point(x, y));
        }

        private static void Offer(Player body, Point trigger, Point source, Point destination,
            List<NavigationTransition> links)
        {
            TileReachCheckSettings.Simple.GetRanges(out int horizontal, out int vertical);
            if (Math.Abs(trigger.X - source.X - 1) > horizontal ||
                Math.Abs(trigger.Y - source.Y + body.height / 32) > vertical) return;
            var from = new Vector2(source.X * 16f + 24f, source.Y * 16f);
            var to = new Vector2(destination.X * 16f + 24f, destination.Y * 16f);
            if (!CompanionMobilityGeometry.ClearBody(CompanionNativeContact.TopLeft(body, to), body.width, body.height)) return;
            links.Add(new NavigationTransition(NavigationAction.Facility, from, to, entryTile: trigger, exitTile: destination,
                irreversible: true, detail: NavigationTraversalDetail.Teleporter));
        }
    }
}
