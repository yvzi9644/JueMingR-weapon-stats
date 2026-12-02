using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    // One observed trail per owner. Supported samples and contact changes
    // stay in traversal order within the same native segment.
    internal sealed class CompanionOwnerTrail
    {
        private const int WitnessCapacity = 128;
        [Flags]
        internal enum Contact : byte
        { Air = 0, Supported = 1, Down = 2, Wet = 4, Rope = 8, Rail = 16, Mount = 32, Door = 64, Ledge = 128 }

        internal struct Sample
        {
            internal long Sequence;
            internal uint Tick;
            internal Vector2 Center, Feet, Velocity;
            internal int Width;
            internal float Gravity;
            internal Contact Mode;
            internal bool Landmark, SupportKnown;
            internal Point? MissingSupportCell;
        }

        private readonly Sample[] witnesses = new Sample[WitnessCapacity];
        private Sample previous, latest;
        private Player observedOwner;
        private bool hasObservation;
        private long write;
        private int witnessStart, witnessCount;
        internal int Segment { get; private set; }
        internal long Latest => hasObservation ? write : 0;
        internal bool TryGetCurrent(out Sample pose)
        {
            pose = previous;
            return hasObservation;
        }

        // A supported owner contributes the contact plane; airborne and
        // medium-specific poses use the same center-relative body target
        // everywhere, including automatic return eligibility.
        internal static Vector2 FollowFeet(Player body, Sample pose) =>
            body.gravDir == pose.Gravity && (pose.Mode & Contact.Supported) != 0 ? pose.Feet :
                pose.Center + new Vector2(0, body.height * .5f * body.gravDir);

        internal static bool FollowInAir(Player body, Sample pose) => body.gravDir == pose.Gravity && pose.SupportKnown &&
            (pose.Mode & (Contact.Supported | Contact.Wet | Contact.Rope | Contact.Rail)) == 0;

        internal void BreakSegment()
        {
            if (!hasObservation) return;
            Segment++;
            hasObservation = false;
            witnessStart = witnessCount = 0;
        }

        internal bool TryConnection(Vector2 from, Vector2 goal, float gravity, long after,
            bool departureOnly, uint now, Predicate<Sample> eligible, out Sample witness, bool recentDeparture = false,
            bool approachBand = false)
        {
            const Contact usableContact = Contact.Supported | Contact.Wet | Contact.Rope | Contact.Rail | Contact.Door;
            const Contact departure = Contact.Ledge | Contact.Rope | Contact.Rail | Contact.Door;
            witness = default;
            float closest = float.MaxValue;
            for (int i = 0; i < witnessCount; i++)
            {
                var point = witnesses[(witnessStart + i) % WitnessCapacity];
                float ownerDistance = Vector2.DistanceSquared(point.Feet, goal);
                if (point.Sequence <= after || point.Gravity != gravity ||
                    (point.Mode & usableContact) == 0 ||
                    !approachBand && !point.Landmark ||
                    approachBand && after == 0 && Math.Abs(from.Y - point.Feet.Y) > 20f ||
                    departureOnly && ((point.Mode & departure) == 0 || Math.Abs(from.Y - point.Feet.Y) > 22f ||
                        (recentDeparture ? unchecked(now - point.Tick) > 120u :
                            unchecked(now - point.Tick) < 150u || ownerDistance <= 256f * 256f)) ||
                    ownerDistance <= 28f * 28f || !eligible(point)) continue;
                float distance = Vector2.DistanceSquared(from, point.Feet);
                // After the first attachment, preserve the witnessed
                // order through corners. Local queries still prove passage.
                if (distance > closest || (after == 0 && distance <= 14f * 14f)) continue;
                witness = point;
                closest = distance;
                if (after != 0) break;
            }
            return witness.Sequence != 0;
        }

        internal void Observe(Player owner, uint tick)
        {
            if (owner == null || !owner.active || owner.dead) { BreakSegment(); return; }
            if (!ReferenceEquals(observedOwner, owner)) BreakSegment();
            // Point at the contacted side, including inverted gravity.
            var feet = CompanionNativeContact.Feet(owner);
            var center = owner.Center;
            var velocity = owner.velocity;
            float gravity = owner.gravDir;
            // More than one body can read this native pose in one world
            // step. A real warp invalidates it even when the tick is unchanged.
            const Contact changingContact = Contact.Down | Contact.Wet | Contact.Rope | Contact.Rail | Contact.Mount;
            var medium = ReadMedium(owner);
            if (hasObservation && previous.Tick == tick && previous.Center == center && previous.Feet == feet &&
                previous.Velocity == velocity && previous.Gravity == gravity && previous.Width == owner.width &&
                (previous.Mode & changingContact) == medium) return;
            bool supportKnown = CompanionNativeContact.TryOwnerSupport(owner, out bool supported, out var missingCell);
            var sample = new Sample { Tick = tick, Center = center, Feet = feet, Velocity = velocity, Width = owner.width,
                Gravity = gravity, Mode = ReadMode(owner, medium, supported), SupportKnown = supportKnown, MissingSupportCell = missingCell };
            if (hasObservation)
            {
                uint elapsed = unchecked(tick - previous.Tick);
                // Native teleports notify the host directly. This also
                // bounds discontinuities without splitting fast native runs.
                float travel = 48 + Math.Max(sample.Velocity.Length(), previous.Velocity.Length()) * Math.Min(12u, elapsed) * 2;
                if (elapsed > 12 || previous.Gravity != gravity ||
                    Vector2.DistanceSquared(sample.Feet, previous.Feet) > travel * travel) BreakSegment();
            }
            bool newSegment = !hasObservation;
            bool leftLedge = !newSegment && supportKnown && (previous.Mode & Contact.Supported) != 0 && !supported &&
                sample.Velocity.Y * owner.gravDir >= 0f;
            sample.Landmark = newSegment || sample.Mode != previous.Mode || supportKnown != previous.SupportKnown ||
                DirectionChanged(previous.Velocity, sample.Velocity);
            if (!newSegment && sample.Landmark &&
                (leftLedge || Vector2.DistanceSquared(latest.Feet, previous.Feet) >= 6 * 6))
            {
                // The last pose before a different support/medium/heading
                // is useful, even if no full sample stride was travelled.
                previous.Landmark = true;
                if (leftLedge) previous.Mode |= Contact.Ledge;
                Append(previous);
            }
            if (sample.Landmark || Vector2.DistanceSquared(latest.Feet, sample.Feet) >= 16 * 16) Append(sample);
            previous = sample;
            observedOwner = owner;
            hasObservation = true;
        }

        private void Append(Sample point)
        {
            point.Sequence = ++write;
            latest = point;
            const Contact usable = Contact.Supported | Contact.Wet | Contact.Rope | Contact.Rail | Contact.Door;
            if (point.Landmark || (point.Mode & usable) != 0) RememberWitness(point);
        }

        private void RememberWitness(Sample point)
        {
            if (!point.SupportKnown &&
                (point.Mode & (Contact.Wet | Contact.Rope | Contact.Rail | Contact.Door)) == 0) return;
            if (witnessCount != 0)
            {
                int last = (witnessStart + witnessCount - 1) % WitnessCapacity;
                if (witnesses[last].Sequence == point.Sequence)
                {
                    witnesses[last] = point;
                    return;
                }
                if (witnesses[last].Mode == point.Mode &&
                    Vector2.DistanceSquared(witnesses[last].Feet, point.Feet) <= 12f * 12f)
                {
                    if (point.Landmark && !witnesses[last].Landmark) witnesses[last] = point;
                    return;
                }
            }
            int next = (witnessStart + witnessCount) % WitnessCapacity;
            witnesses[next] = point;
            if (witnessCount == WitnessCapacity) witnessStart = (witnessStart + 1) % WitnessCapacity;
            else witnessCount++;
        }

        private static bool DirectionChanged(Vector2 before, Vector2 after) =>
            before.LengthSquared() >= 1 && after.LengthSquared() >= 1 &&
            Vector2.Dot(before, after) < before.Length() * after.Length() * .65f;

        private static Contact ReadMedium(Player player)
        {
            Contact result = Contact.Air;
            if (player.stairFall) result |= Contact.Down;
            if (player.wet) result |= Contact.Wet;
            if (player.pulley) result |= Contact.Rope;
            if (player.onTrack) result |= Contact.Rail;
            if (player.mount.Active) result |= Contact.Mount;
            return result;
        }

        private static Contact ReadMode(Player player, Contact medium, bool supported)
        {
            Contact result = supported ? medium | Contact.Supported : medium;
            // Open leaves are still a useful landmark at a narrow door.
            Point at = player.Center.ToTileCoordinates();
            var tile = CompanionMobilityGeometry.Known(at.X, at.Y) ? Main.tile[at.X, at.Y] : null;
            if (tile != null && tile.nactive() && (tile.type == TileID.OpenDoor || tile.type == TileID.ClosedDoor))
                result |= Contact.Door;
            return result;
        }
    }
}
