using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal readonly struct FishingCastCapability : IEquatable<FishingCastCapability>
    {
        private readonly (int Rod, int Bobber, float Speed, float Gravity, int Width, int Height, int Mount, bool Seated) state;

        internal FishingCastCapability(Player body, Item rod)
        {
            state = (rod.type, CompanionFishingCast.Bobber(body, rod), rod.shootSpeed, body.gravDir, body.width, body.height,
                body.mount.Active ? body.mount.Type : -1, body.sitting.isSitting);
        }

        public bool Equals(FishingCastCapability other) => state == other.state;
        public override bool Equals(object obj) => obj is FishingCastCapability other && Equals(other);
        public override int GetHashCode() => state.GetHashCode();
        internal bool SameSurfaceBound(FishingCastCapability other) => state.Speed == other.state.Speed;
    }

    internal sealed class FishingArcRejections
    {
        internal readonly Dictionary<(FishingCastCapability Capability, Vector2 Origin, Vector2 Center, Vector2 Feet,
            Rectangle Surface, Point? Reference, float Pitch, int Side), (Rectangle Bounds, int Revision)> Angles =
            new Dictionary<(FishingCastCapability, Vector2, Vector2, Vector2, Rectangle, Point?, float, int), (Rectangle, int)>();
    }

    internal sealed class CompanionFishingCast
    {
        internal const int AnglesPerTurn = 2;
        internal const int FlightLimit = 180;
        private const int Size = 14;
        private const int Half = Size / 2;
        private readonly List<(float Pitch, int Side)> angles = new List<(float, int)>(95);
        private Dictionary<Point, int> footprint = new Dictionary<Point, int>();
        private Dictionary<Point, int> bestFootprint;
        private readonly Point? reference;
        private readonly long lowerBound;
        private long bestRank = long.MaxValue;
        private int bestAngle = -1;
        private Point testedWetCell;
        private readonly int direction;
        private readonly Vector2 origin, bodyCenter, feet;
        private readonly float speed;
        private readonly FishingCastCapability capability;
        private readonly FishingArcRejections rejections;
        private readonly Rectangle targetSurface;
        private int nextAngle;
        private Dictionary<int, Point> missingAngles;
        private Point? unqueuedDependency;
        private HashSet<(Rectangle Bounds, int Revision)> comparedRejections;
        private int checkedRejectionsAt = -1;
        private bool rejectedTerrainStale;
        internal readonly int RodType, BobberType;
        internal readonly float Gravity;
        internal readonly CompanionFishingWater.Entry Entry;
        internal Point WetCell { get; private set; }
        internal int Side => direction;
        internal Vector2 Aim { get; private set; }
        internal int Facing { get; private set; }
        internal bool Found { get; private set; }
        internal bool Ranked => reference.HasValue;
        internal bool ReusedRejection { get; private set; }
        internal int TerrainRevision;
        internal bool Exhausted => nextAngle >= angles.Count && (missingAngles == null || missingAngles.Count == 0);
        internal Rectangle? ReadBounds { get; private set; }
        internal IEnumerable<(Rectangle Bounds, int Revision)> ComparedRejections => comparedRejections;
        internal Rectangle? WinningReadBounds => FootprintBounds(bestFootprint ?? footprint);
        internal int LastSteps { get; private set; }

        internal CompanionFishingCast(Player actor, Item rod, CompanionFishingWater.Entry entry) :
            this(actor, rod, entry, new Rectangle(entry.Cell.X, entry.Cell.Y, 1, 1)) { }

        internal CompanionFishingCast(Player actor, Item rod, CompanionFishingWater.Entry entry, Rectangle targetSurface,
            bool sweepAngles = true, Point? reference = null, FishingArcRejections rejections = null)
        {
            RodType = rod.type;
            BobberType = Bobber(actor, rod);
            Gravity = actor.gravDir;
            capability = new FishingCastCapability(actor, rod);
            Entry = entry;
            this.targetSurface = targetSurface;
            this.reference = reference;
            this.rejections = rejections;
            if (reference is Point from && targetSurface.Width > 0)
                lowerBound = Rank(from, new Point(Math.Max(targetSurface.Left, Math.Min(targetSurface.Right - 1, from.X)), targetSurface.Top));
            bodyCenter = actor.Center;
            feet = CompanionNativeContact.Feet(actor);
            origin = actor.RotatedRelativePoint(actor.MountedCenter);
            speed = rod.shootSpeed;
            Vector2 delta = entry.Surface - origin;
            direction = delta.X < 0 ? -1 : 1;
            angles.Add(((float)Math.Atan2(delta.Y, Math.Abs(delta.X)), direction));
            AddBallisticAngles(delta, direction);
            if (sweepAngles)
            {
                // Only a ranked cast from inside the waterline can improve
                // on the other side of this same real stand. Keep the same
                // two-angle grant while testing both launch directions.
                AddSweep(direction);
                if (Ranked && origin.X > targetSurface.Left * 16f && origin.X < targetSurface.Right * 16f)
                    AddSweep(-direction);
            }
        }

        private void AddSweep(int side)
        {
            for (int degrees = 88; degrees >= -88; degrees -= 2)
                angles.Add((MathHelper.ToRadians(degrees), side));
            angles.Add((MathHelper.ToRadians(-89.8f), side));
            angles.Add((MathHelper.ToRadians(89.8f), side));
        }

        internal static int Bobber(Player actor, Item rod) => actor.overrideFishingBobber >= 0 ? actor.overrideFishingBobber : rod.shoot;

        internal static float UpwardTravelBound(float speed)
        {
            // The native step adds .2 downward velocity and caps falling
            // speed at 15.9. A .3 reflection does not regain its fall height.
            float upward = Math.Max(speed, 15.9f * .3f);
            return upward * upward / .4f + upward + Size * 2;
        }

        private void AddBallisticAngles(Vector2 delta, int side)
        {
            if (speed <= 0f) return;
            float xSum = 0, drag = 1, lastPower = float.MaxValue;
            Vector2 last = Vector2.Zero;
            for (int step = 1; step <= FlightLimit; step++)
            {
                drag *= .98f;
                xSum += drag;
                var required = new Vector2(Math.Abs(delta.X) / xSum, delta.Y / step - .1f * (step + 1));
                float power = required.Length() - speed;
                if (step > 1 && (power <= 0f) != (lastPower <= 0f))
                {
                    float t = lastPower / (lastPower - power);
                    Vector2 solution = Vector2.Lerp(last, required, t);
                    float angle = (float)Math.Atan2(solution.Y, solution.X);
                    angles.Add((angle, side));
                    angles.Add((angle - .008f, side));
                    angles.Add((angle + .008f, side));
                }
                last = required;
                lastPower = power;
            }
        }

        internal bool Matches(Player actor, Item rod) => capability.Equals(new FishingCastCapability(actor, rod)) &&
            Vector2.DistanceSquared(origin, actor.RotatedRelativePoint(actor.MountedCenter)) <= 9;

        internal bool MatchesLaunchPose(Player body) => origin == body.RotatedRelativePoint(body.MountedCenter) &&
            bodyCenter == body.Center && feet == CompanionNativeContact.Feet(body);

        internal bool TerrainCurrent(Func<int, int, Tile> read)
        {
            foreach (var cell in bestFootprint ?? footprint)
            {
                var tile = read(cell.Key.X, cell.Key.Y);
                if (tile == null || cell.Value != Stamp(tile)) return false;
            }
            return true;
        }

        internal bool ComparisonTerrainCurrent(WorldMemory terrain)
        {
            if (terrain == null) return true;
            if (ReadBounds is Rectangle examined && terrain.SiteTerrainChanged(examined, TerrainRevision)) return false;
            if (comparedRejections == null) return true;
            if (checkedRejectionsAt == terrain.SiteTerrainStamp) return !rejectedTerrainStale;
            checkedRejectionsAt = terrain.SiteTerrainStamp;
            foreach (var proof in comparedRejections)
                if (terrain.SiteTerrainChanged(proof.Bounds, proof.Revision)) rejectedTerrainStale = true;
            return !rejectedTerrainStale;
        }

        internal void Reject(Rectangle? nativeBounds = null, int nativeRevision = 0)
        {
            bool nativeProof = nativeBounds.HasValue && bestAngle >= 0 && rejections != null;
            if (nativeProof)
            {
                var actual = nativeBounds.Value;
                if (WinningReadBounds is Rectangle predicted) actual = Rectangle.Union(actual, predicted);
                var proof = (actual, nativeRevision);
                rejections.Angles[AngleKey(angles[bestAngle])] = proof;
                // This result already removes the native attempt, even
                // when the cursor has no further legal angle to publish.
                RememberRejection(proof);
            }
            Found = false;
            footprint.Clear();
            bestFootprint?.Clear();
            bestRank = long.MaxValue;
            int failed = bestAngle;
            bestAngle = -1;
            if (reference.HasValue)
            {
                // A native miss cannot become the same best arc again on
                // this stance. Resume the bounded scan of its other angles.
                if (!nativeProof && failed >= 0)
                    (rejectedAngles ?? (rejectedAngles = new HashSet<int>())).Add(failed);
                bestAngle = -1;
                bestRank = long.MaxValue;
                nextAngle = 0;
                missingAngles?.Clear();
            }
        }

        private HashSet<int> rejectedAngles;

        private (FishingCastCapability, Vector2, Vector2, Vector2, Rectangle, Point?, float, int) AngleKey((float Pitch, int Side) angle) =>
            (capability, origin, bodyCenter, feet, targetSurface, reference, angle.Pitch, angle.Side);

        private bool KnownRejected((float Pitch, int Side) angle, WorldMemory terrain)
        {
            if (rejections == null) return false;
            var key = AngleKey(angle);
            if (!rejections.Angles.TryGetValue(key, out var proof)) return false;
            if (terrain?.SiteTerrainChanged(proof.Bounds, proof.Revision) != true)
            {
                // A skipped arc still participates in this comparison. Its
                // native flight can have read cells the winner never touched.
                RememberRejection(proof);
                return ReusedRejection = true;
            }
            rejections.Angles.Remove(key);
            return false;
        }

        private void RememberRejection((Rectangle Bounds, int Revision) proof)
        {
            if ((comparedRejections ?? (comparedRejections = new HashSet<(Rectangle, int)>())).Add(proof)) checkedRejectionsAt = -1;
        }

        private static Rectangle? FootprintBounds(Dictionary<Point, int> cells)
        {
            Rectangle? bounds = null;
            foreach (var cell in cells.Keys)
            {
                if (bounds?.Contains(cell) == true) continue;
                var area = new Rectangle(cell.X, cell.Y, 1, 1);
                bounds = bounds is Rectangle prior ? Rectangle.Union(prior, area) : area;
            }
            return bounds;
        }

        private static long Rank(Point from, Point to)
        {
            long x = (long)from.X - to.X, y = (long)from.Y - to.Y;
            return x * x + y * y;
        }

        internal bool CanResume(Func<int, int, Tile> read)
        {
            if (unqueuedDependency is Point missing) return read(missing.X, missing.Y) != null;
            if (missingAngles != null)
                foreach (var cell in missingAngles.Values)
                    if (WorldTileKnowledge.CellKnown(cell.X, cell.Y)) return true;
            return false;
        }

        internal CompanionFishingWater.Result Advance(Func<int, int, Tile> read, int anglesPerTurn = AnglesPerTurn) =>
            AdvanceAvailable(read, null, anglesPerTurn);

        internal CompanionFishingWater.Result AdvanceAvailable(Func<int, int, Tile> read, Action<Point> request,
            int anglesPerTurn = AnglesPerTurn, WorldMemory terrain = null)
        {
            unqueuedDependency = null;
            LastSteps = 0;
            using (CompanionCollisionScope.Save())
            {
                while (anglesPerTurn-- > 0 && !Exhausted && !Found)
                {
                    int ready = -1;
                    if (missingAngles != null)
                        foreach (var denied in missingAngles)
                        {
                            if (WorldTileKnowledge.CellKnown(denied.Value.X, denied.Value.Y))
                                ready = ready >= 0 ? ready : denied.Key;
                            else request?.Invoke(denied.Value);
                        }
                    if (ready < 0 && nextAngle >= angles.Count) return CompanionFishingWater.Result.Unknown;
                    int index = ready < 0 ? nextAngle : ready;
                    var angle = angles[index];
                    if (rejectedAngles?.Contains(index) == true || KnownRejected(angle, terrain))
                    {
                        if (ready >= 0) missingAngles.Remove(index);
                        else nextAngle++;
                        continue;
                    }
                    var heading = new Vector2((float)Math.Cos(angle.Pitch) * angle.Side, (float)Math.Sin(angle.Pitch));
                    var result = Test(heading, angle.Side, read, out var missing);
                    if (result == CompanionFishingWater.Result.Unknown)
                    {
                        if (request == null || !missing.HasValue || WorldTileKnowledge.CellKnown(missing.Value.X, missing.Value.Y))
                        {
                            unqueuedDependency = missing;
                            return result;
                        }
                        if (missingAngles == null) missingAngles = new Dictionary<int, Point>();
                        missingAngles[index] = missing.Value;
                        request(missing.Value);
                    }
                    else if (ready >= 0) missingAngles.Remove(index);
                    if (ready < 0) nextAngle++;
                    if (result != CompanionFishingWater.Result.Ready) continue;
                    long rank = reference is Point from ? Rank(from, testedWetCell) : 0;
                    if (rank >= bestRank) continue;
                    bestRank = rank;
                    bestAngle = index;
                    WetCell = testedWetCell;
                    Aim = origin + heading * 420;
                    Facing = heading.X > 0 ? 1 : -1;
                    if (Ranked)
                    {
                        var prior = bestFootprint;
                        bestFootprint = footprint;
                        footprint = prior ?? new Dictionary<Point, int>();
                    }
                    // First executable angle is enough for ordinary fishing.
                    // A ranked search can finish early only at its lower bound.
                    Found = !reference.HasValue || bestRank == lowerBound;
                }
            }
            if (!Found && Exhausted && bestAngle >= 0) Found = true;
            return Found || Exhausted ? CompanionFishingWater.Result.Ready : CompanionFishingWater.Result.Pending;
        }

        private CompanionFishingWater.Result Test(Vector2 heading, int side, Func<int, int, Tile> read, out Point? missing)
        {
            missing = null;
            // ItemCheck_Shoot uses RotatedRelativePoint(MountedCenter) and
            // normalizes the real cursor vector at shootSpeed for these rods.
            // All 1.4.6.1 vanilla AI-61 bobbers use a 14x14 collision box.
            Vector2 velocity = heading * speed;
            Vector2 center = origin;
            footprint.Clear();
            int stalled = 0;
            for (int i = 0; i < FlightLimit; i++)
            {
                LastSteps++;
                if (center.X < 32 || center.Y < 32 || center.X > (Main.maxTilesX - 2) * 16 ||
                    center.Y > (Main.maxTilesY - 2) * 16 || Vector2.DistanceSquared(center, bodyCenter) > 900 * 900)
                    break;
                if (velocity.Y == 0f) velocity.X *= .95f;
                velocity.X *= .98f;
                velocity.Y = Math.Min(15.9f, velocity.Y + .2f);
                Vector2 position = center - new Vector2(Half);
                if (!ObserveSpan(position, velocity, read, out missing)) return CompanionFishingWater.Result.Unknown;
                if (Collision.WetCollision(position, Size, Size))
                {
                    var cell = center.ToTileCoordinates();
                    // Initial wet detection can straddle the air tile above
                    // the surface, but cannot stand in for an adjacent pool.
                    if (cell.X < targetSurface.Left || cell.X >= targetSurface.Right ||
                        Math.Abs(cell.Y - targetSurface.Top) > 1) return CompanionFishingWater.Result.Pending;
                    // Keep the precise wet entry. Quantity and pond checks
                    // must follow the actual predicted contact column.
                    var tile = read(cell.X, targetSurface.Top);
                    if (tile == null)
                    {
                        missing = new Point(cell.X, targetSurface.Top);
                        return CompanionFishingWater.Result.Unknown;
                    }
                    var surface = new Vector2(center.X, (targetSurface.Top + 1) * 16 - tile.liquid / 16);
                    if (!CompanionFishingWater.MeasureTile(tile) || !CompanionFishingWater.WithinCircle(feet, surface))
                        return CompanionFishingWater.Result.Pending;
                    testedWetCell = new Point(cell.X, targetSurface.Top);
                    return CompanionFishingWater.Result.Ready;
                }
                Vector2 moved = Move(position, ref velocity);
                center += moved;
                stalled = moved.LengthSquared() < .02f ? stalled + 1 : 0;
                if (stalled >= 4 || center.Y > (Entry.Cell.Y + 3) * 16 && velocity.Y >= 0 ||
                    side * (center.X - (side > 0 ? targetSurface.Right * 16 + 8 : targetSurface.Left * 16 - 8)) > 0)
                    break;
            }
            return CompanionFishingWater.Result.Pending;
        }

        private static Vector2 Move(Vector2 position, ref Vector2 velocity)
        {
            // Vanilla subdivides fast shots by their collision size. Bobbers
            // normally pass downward through platforms, unlike player feet.
            Vector2 start = position;
            Vector2 incoming = velocity;
            float distance = incoming.Length();
            if (distance <= Size)
            {
                Vector2 step = Collision.TileCollision(position, incoming, Size, Size, true, true);
                Vector4 slope = Collision.SlopeCollision(position, step, Size, Size, 0f, fall: true);
                velocity = new Vector2(slope.Z, slope.W);
                position = new Vector2(slope.X, slope.Y) + velocity;
            }
            else
            {
                Vector2 heading = incoming / distance;
                if (Collision.TileCollision(position, incoming, Size, Size, true, true).Y == 0f) heading.Y = 0f;
                velocity = Vector2.Zero;
                while (distance > 0f)
                {
                    float length = Math.Min(distance, Size);
                    distance -= length;
                    Vector2 step = Collision.TileCollision(position, heading * length, Size, Size, true, true, 1,
                        ignoreDoors: false, ignoreAetheriumPlatforms: false, hoik: true);
                    position += step;
                    Vector4 slope = Collision.SlopeCollision(position, step, Size, Size, 0f, fall: true);
                    position = new Vector2(slope.X, slope.Y);
                    velocity += new Vector2(slope.Z, slope.W);
                }
            }
            // Collision and the bobber's reflected speed are separate native
            // results. Use a bounded forecast and confirm with the real wet bit.
            if (Math.Abs(velocity.X - incoming.X) > .0001f) velocity.X = incoming.X * -.3f;
            if (Math.Abs(velocity.Y - incoming.Y) > .0001f && incoming.Y > 1f) velocity.Y = incoming.Y * -.3f;
            return position - start;
        }

        private bool ObserveSpan(Vector2 position, Vector2 velocity, Func<int, int, Tile> read, out Point? missing)
        {
            missing = null;
            int left = (int)(Math.Min(position.X, position.X + velocity.X) / 16) - 1;
            int right = (int)((Math.Max(position.X, position.X + velocity.X) + Size) / 16) + 1;
            int top = (int)(Math.Min(position.Y, position.Y + velocity.Y) / 16) - 1;
            int bottom = (int)((Math.Max(position.Y, position.Y + velocity.Y) + Size) / 16) + 1;
            for (int x = left; x <= right; x++) for (int y = top; y <= bottom; y++)
            {
                var key = new Point(x, y);
                if (footprint.ContainsKey(key)) continue;
                var tile = read(x, y);
                if (tile == null)
                {
                    missing = key;
                    return false;
                }
                footprint.Add(key, Stamp(tile));
                if (!(ReadBounds is Rectangle prior)) ReadBounds = new Rectangle(x, y, 1, 1);
                else if (!prior.Contains(key)) ReadBounds = Rectangle.Union(prior, new Rectangle(x, y, 1, 1));
            }
            return true;
        }

        private static int Stamp(Tile tile) => tile.liquid | (tile.liquidType() << 8) | (tile.slope() << 10) |
            (tile.halfBrick() ? 1 << 13 : 0) | (tile.inActive() ? 1 << 14 : 0) | (tile.active() ? (tile.type + 1) << 15 : 0);
    }
}
