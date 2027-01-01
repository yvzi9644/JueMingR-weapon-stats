using System;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal static class CompanionNativeContact
    {
        [ThreadStatic] private static bool hasReadScope, hasLoadedBounds;
        [ThreadStatic] private static Rectangle loadedBounds;

        // Only availability of a proved rectangle is shared. Each sweep
        // still runs native collision with its own pose, inputs and shape.
        // In particular, discard the proof before Player.Update can change it.
        internal readonly struct ReadScope : IDisposable
        {
            private readonly bool previousScope, previousLoaded;
            private readonly Rectangle previousBounds;
            internal ReadScope(bool begin)
            {
                previousScope = hasReadScope;
                previousLoaded = hasLoadedBounds;
                previousBounds = loadedBounds;
                hasReadScope = begin;
                hasLoadedBounds = false;
            }
            public void Dispose()
            {
                hasReadScope = previousScope;
                hasLoadedBounds = previousLoaded;
                loadedBounds = previousBounds;
            }
        }

        internal static ReadScope BeginReadScope() => new ReadScope(true);

#if DEBUG
        [ThreadStatic] private static int reads, predictions, brakingTicks;
        internal static int Reads => reads;
        internal static int Predictions => predictions;
        internal static int BrakingTicks => brakingTicks;
        internal static void RecordBrakingTick() => brakingTicks++;
#endif
        internal static Vector2 Feet(Player body) => body.gravDir < 0 ? body.Top : body.Bottom;
        internal static Vector2 TopLeft(Player body, Vector2 feet) =>
            feet - new Vector2(body.width * .5f, body.gravDir < 0 ? 0f : body.height);

        internal static bool AlwaysIgnoresMountPlatforms(int mount) =>
            mount >= 0 && (Terraria.ID.MountID.Sets.Cart[mount] || mount == 7 || mount == 8 || mount == 12 ||
                mount == 23 || mount == 44 || mount == 48);

        internal struct Step
        {
            internal Vector2 Position, Velocity;
            internal bool Ground, Wall, Known, WaterSurface, StairFall;
            internal Point? MissingCell;
        }
        private const float NativeSlopeRestSpeed = .0101f;

        // Mount.Acceleration is the unmodified definition. Mount.Hover
        // halves both lift and drag for dry, unboosted Fishron. Player's
        // separate releaseUp launch still uses the raw value.
        internal static float HoverAcceleration(Player body) =>
            body.mount.Type == MountID.CuteFishron && !body.MountFishronSpecial
                ? body.mount.Acceleration * .5f : body.mount.Acceleration;

        // Speed along the requested vertical direction, before reversal.
        // Bat and Pixie hard-clamp to dash speed. An external impulse above
        // the ordinary hover cap is not erased by pressing the same key.
        internal static float HoverPressSpeed(Player body, float speed)
        {
            bool compact = body.mount.Type == MountID.Bat || body.mount.Type == MountID.Pixie;
            return Math.Min(speed + HoverAcceleration(body), compact ? body.mount.DashSpeed : Math.Max(speed, 8f));
        }

        // In the non-hover Flight branch a positive Y speed loses five
        // impulses per tick. Selective flight borrows the live wing stats.
        internal static float FlightImpulse(Player body) =>
            body.mount.Type == MountID.Velociraptor && body.wingsLogic > 0
                ? .1f * body.GetWingStats(body.wingsLogic).AccRunAccelerationMult : .1f;

        // Player.Update repeats DryCollision with X zero for a slime jump.
        // The second displacement does not double the stored velocity.
        internal static float FlightTravel(Player body, float vertical) =>
            body.mount.IsConsideredASlimeMount && !body.SlimeDontHyperJump ? 2f * vertical : vertical;

        // Hover uses the same Down key as platform release. Keep just enough
        // descent to coast into support with Down up, including one stairFall
        // update while crossing the receiving platform's slope.
        internal static bool DropDown(Player body, bool platform, float depth, float remaining, float descent,
            bool crossIntermediate = false)
        {
            if (body.gravDir < 0) return false;
            if (platform && depth <= 6f) return true;
            if (!body.mount.CanHover())
            {
                // Keep native Down across the intermediate one-way faces,
                // then allow its stair state and the foot to recatch.
                float next = DropSpeed(body, descent, false);
                return crossIntermediate && remaining > Math.Max(5f, next + 1f);
            }
            float acceleration = HoverAcceleration(body);
            float coast = Math.Max(0f, descent - acceleration);
            return remaining > Math.Max(.01f, coast + Math.Max(0f, coast - acceleration));
        }

        internal static float DropSpeed(Player body, float descent, bool down)
        {
            if (!body.mount.CanHover())
                return Math.Min(descent + Math.Max(.05f, body.gravity), Math.Max(4f, body.maxFallSpeed));
            if (down) return HoverPressSpeed(body, descent);
            return Math.Max(0f, descent - HoverAcceleration(body));
        }

        internal static bool CanReleasePlatform(Player body, Vector2 position, Vector2 velocity, bool stairFall)
        {
            var contact = PlatformContact.Native(body, true, stairFall);
            float stepY = DropSpeed(body, velocity.Y, true);
            return stepY > 0f && TryMove(body, position, new Vector2(velocity.X, stepY), contact, false, out var release) &&
                !release.Ground && release.Position.Y > position.Y;
        }
        internal readonly struct PlatformContact
        {
            internal readonly bool FallThrough, IgnorePlatforms, StairFall;

            internal PlatformContact(bool fallThrough, bool ignorePlatforms, bool stairFall)
            { FallThrough = fallThrough; IgnorePlatforms = ignorePlatforms; StairFall = stairFall; }

            // A geometry query may explicitly omit platforms. That is
            // stronger than native Down and must not simulate its input.
            internal static PlatformContact Geometry(bool platforms) => new PlatformContact(!platforms, !platforms, !platforms);

            internal static PlatformContact Native(Player body, bool down, bool stairFall)
            {
                int mount = body.mount.Type;
                bool forcedFall = body.gravDir < 0 || body.GoingDownWithGrapple || body.pulley ||
                    body.mount.Active && AlwaysIgnoresMountPlatforms(mount);
                bool ignorePlatforms = forcedFall || body.mount.Active && mount == 55 && body.slideDir != 0;
                return new PlatformContact(down || forcedFall, ignorePlatforms, stairFall || ignorePlatforms || down ||
                    body.grappling[0] >= 0);
            }
        }
        internal static bool Loaded(int x,int y) => y < Main.maxTilesY - 42 && CollisionTile(x, y);

        // Collision can inspect neighbors beyond the playable area. Keep
        // that read separate from ordinary terrain/interaction candidates.
        internal static bool CollisionTile(int x, int y)
        {
#if DEBUG
            reads++;
#endif
            return Main.tile != null && x>=1 && y>=1 && x<Main.maxTilesX-1 && y<Main.maxTilesY-1 && Main.tile[x,y]!=null &&
                (Main.netMode!=1 || Main.sectionManager!=null && Main.sectionManager.TileLoaded(x,y)) &&
                !CompanionPendingSteps.Contains(x, y);
        }

        internal static Point? FirstUnknownFootprint(Player body, Vector2 from, Vector2 velocity) =>
            FirstUnknownFootprint(body.width, body.height, from, velocity);

        internal static Point? FirstUnknownFootprint(int width, int height, Vector2 from, Vector2 velocity)
        {
            var bounds = FootprintBounds(width, height, from, velocity);
            return WorldTileKnowledge.FirstUnknownSection(bounds) ?? CompanionPendingSteps.FirstIn(bounds);
        }

        internal static bool Footprint(int width,int height,Vector2 from,Vector2 velocity)
        {
            // Player.BordersMovement limits the body (in skyblock its
            // top), not the two extra rows used by StepDown. Test the
            // actual pose, never an unclipped velocity into a solid floor.
            if (from.Y + (Main.skyblockWorld ? 0 : height) > Main.bottomWorld - 640f) return false;
            var bounds = FootprintBounds(width, height, from, velocity);
            if (hasReadScope && hasLoadedBounds && loadedBounds.Contains(bounds)) return true;
            for(int x=bounds.Left;x<bounds.Right;x++) for(int y=bounds.Top;y<bounds.Bottom;y++)
                if (!CollisionTile(x, y)) return false;
            if (hasReadScope)
            {
                loadedBounds = bounds;
                hasLoadedBounds = true;
            }
            return true;
        }

        internal static Rectangle FootprintBounds(int width, int height, Vector2 from, Vector2 velocity)
        {
            // Two tiles cover Tile/SlopeCollision neighbors plus StepUp headroom
            // and StepDown's two foot rows, including the swept body.
            int x0=(int)Math.Floor(Math.Min(from.X,from.X+velocity.X)/16)-2;
            int x1=(int)Math.Floor((Math.Max(from.X,from.X+velocity.X)+width)/16)+2;
            int y0=(int)Math.Floor(Math.Min(from.Y,from.Y+velocity.Y)/16)-2;
            int y1=(int)Math.Floor((Math.Max(from.Y,from.Y+velocity.Y)+height)/16)+2;
            return new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }
        internal static bool TryMove(Player body, Vector2 position, Vector2 velocity, PlatformContact contact,
            bool steps, out Step result, bool throughDoor = false)
        {
            return TryMoveShape(body, body.width, body.height, position, velocity, contact, steps, out result, throughDoor);
        }

        // Qualify a dismounted shape without mutating the live actor.
        internal static bool TryMoveShape(Player body, int width, int height, Vector2 position, Vector2 velocity,
            PlatformContact contact, bool steps, out Step result, bool throughDoor = false)
        {
#if DEBUG
            predictions++;
#endif
            using (CompanionCollisionScope.Save())
                return Move(body, width, height, position, velocity, contact, steps, out result, throughDoor);
        }

        private static bool Move(Player body, int width, int height, Vector2 position, Vector2 velocity,
            PlatformContact contact, bool steps, out Step result, bool throughDoor)
        {
            result = default;
            if (!Footprint(width, height, position, velocity))
            {
                result.MissingCell = FirstUnknownFootprint(width, height, position, velocity);
                return false;
            }
            int direction = body.gravDir < 0 ? -1 : 1;
            if(steps && !contact.IgnorePlatforms && direction == 1)
            {
                Vector4 down=throughDoor ? CompanionDoorCollision.WalkDownSlope(position,velocity,width,height,body.gravity) :
                    Collision.WalkDownSlope(position,velocity,width,height,body.gravity);
                position=new Vector2(down.X,down.Y);velocity=new Vector2(down.Z,down.W);
                float stepSpeed=0,gfx=0;
                bool waterWalk = body.waterWalk || body.waterWalk2;
                if(velocity.Y==body.gravity)
                {
                    if(throughDoor) CompanionDoorCollision.StepDown(ref position,ref velocity,width,height,ref stepSpeed,ref gfx,1,waterWalk);
                    else Collision.StepDown(ref position,ref velocity,width,height,ref stepSpeed,ref gfx,1,waterWalk);
                }
                if(velocity.Y>=body.gravity && !contact.FallThrough)
                {
                    if(throughDoor) CompanionDoorCollision.StepUp(ref position,ref velocity,width,height,ref stepSpeed,ref gfx,1,body.controlUp,0);
                    else Collision.StepUp(ref position,ref velocity,width,height,ref stepSpeed,ref gfx,1,body.controlUp);
                }
                if (!Footprint(width, height, position, velocity))
                {
                    result.MissingCell = FirstUnknownFootprint(width, height, position, velocity);
                    return false;
                }
            }
            Vector2 actual=ResolveGroundContact(body, width, height, position,velocity,contact,throughDoor,out bool waterSurface);
            bool ground=velocity.Y * direction > 0 && actual.Y * direction < velocity.Y * direction;
            bool wall=Math.Abs(actual.X-velocity.X)>.1f;
            position+=actual; Vector2 advanced=position;
            Vector4 slope=throughDoor ? CompanionDoorCollision.SlopeCollision(position,actual,width,height,body.gravity,contact.StairFall,false) :
                Collision.SlopeCollision(position,actual,width,height,body.gravity,contact.StairFall);
            bool stairFall = Collision.stairFall || contact.FallThrough && contact.StairFall;
            position=new Vector2(slope.X,slope.Y);
            ground |= velocity.Y * direction >= 0 && (position.Y - advanced.Y) * direction < -.001f &&
                slope.W * direction <= NativeSlopeRestSpeed;
            result=new Step{Position=position,Velocity=new Vector2(slope.Z,slope.W),Ground=ground,Wall=wall,
                Known=Footprint(width, height, position,Vector2.Zero),WaterSurface=waterSurface && position.Y == advanced.Y,StairFall=stairFall};
            if (!result.Known) result.MissingCell = FirstUnknownFootprint(width, height, position, Vector2.Zero);
            return result.Known && ClearBody(body,width,height,position,throughDoor);
        }
        internal static bool Supported(Player body,Vector2 position,bool platforms=true)
        {
            // Liquid forbids a dry trajectory prediction, but still permits
            // native bottom support and a normal released jump input.
            if (body == null || body.shimmering || body.grappling[0] >= 0 || body.carpetFrame != -1 || body.IsRidingTracks)
                return false;
            return TryMove(body, position, new Vector2(0f, body.gravDir < 0 ? -2 : 2),
                platforms ? PlatformContact.Native(body, false, false) : PlatformContact.Geometry(false), false, out var contact) &&
                contact.Ground;
        }

        internal static bool ObservedSupport(Player body) => ObserveFooting(body, out _);

        internal static bool ObserveFooting(Player body, out bool obstructed) =>
            TryObserveSupport(body, out bool supported, out _, out obstructed) && supported;

        private static bool TryObserveSupport(Player body, out bool supported, out Point? missingCell, out bool obstructed)
        {
            obstructed = false;
            supported = false;
            missingCell = null;
            if (body == null || body.shimmering || body.grappling[0] >= 0 || body.carpetFrame != -1 || body.IsRidingTracks)
                return true;
            float vertical = body.velocity.Y * body.gravDir;
            if (vertical < -NativeSlopeRestSpeed) return true;
            var contact = PlatformContact.Native(body, body.controlDown, body.stairFall);
            float stepY = MathHelper.Clamp(body.gravity + Math.Max(0, vertical), .05f,
                Math.Max(.05f, body.maxFallSpeed)) * body.gravDir;
            if (!TryMove(body, body.position, new Vector2(0, stepY), contact, false, out Step step))
            {
                // The unloaded section can touch the swept shoulder or
                // the next support row while the owner's feet remain known.
                missingCell = step.MissingCell;
                // A real floor clip with a blocked body (e.g. opposing
                // slopes) is neither a usable footing nor a free fall.
                // Never infer it from an unloaded or swept-to contact.
                obstructed = step.Known && step.Ground && body.velocity == Vector2.Zero;
                return step.Known;
            }
            // Native Y velocity can still be the previous clipped
            // displacement in the first frame on a floor. Admit that
            // precise contact, never an approaching sweep's endpoint.
            supported = step.Ground && (vertical <= 1 || Vector2.DistanceSquared(step.Position, body.position) <= .0001f);
            return true;
        }
        private static bool ClearBody(Player body,int width,int height,Vector2 position,bool throughDoor=false)
        {
            bool overlaps = throughDoor ? CompanionDoorCollision.SolidCollision(position,width,height) :
                Collision.SolidCollision(position,width,height);
            if(!overlaps)return true;
            int minX=(int)position.X/16,maxX=(int)(position.X+width-.01f)/16;
            int minY=(int)position.Y/16,maxY=(int)(position.Y+height-.01f)/16;
            for(int x=minX;x<=maxX;x++)for(int y=minY;y<=maxY;y++)
            {
                var tile=throughDoor ? CompanionDoorCollision.ReadTile(Main.tile,x,y) : Main.tile[x,y];
                if(!tile.active() || tile.inActive() || !Main.tileSolid[tile.type] || Main.tileSolidTop[tile.type] || tile.slope()!=0)continue;
                if(position.Y+height>y*16+(tile.halfBrick()?8:0) && position.Y<(y+1)*16)return false;
            }
            Vector4 slope=throughDoor ? CompanionDoorCollision.SlopeCollision(position,Vector2.Zero,width,height,body.gravity,false,false) :
                Collision.SlopeCollision(position,Vector2.Zero,width,height,body.gravity);
            return Vector2.DistanceSquared(position,new Vector2(slope.X,slope.Y))<=4;
        }

        private static Vector2 ResolveGroundContact(Player body, int width, int height, Vector2 from, Vector2 velocity, PlatformContact contact,
            bool throughDoor, out bool waterSurface)
        {
            waterSurface = false;
            int direction = body.gravDir < 0 ? -1 : 1;
            bool hoik = width > 16 && height > 16;
            var actual = throughDoor ? CompanionDoorCollision.TileCollision(from, velocity, width, height,
                contact.FallThrough, contact.IgnorePlatforms, direction, false, false, hoik) :
                Collision.TileCollision(from, velocity, width, height, contact.FallThrough, contact.IgnorePlatforms,
                    direction, hoik: hoik);
            if (direction < 0 || actual.Y <= 0 || body.wet || !(body.waterWalk || body.waterWalk2)) return actual;
            return WaterStep(from, actual, width, height, contact.FallThrough, out waterSurface);
        }

        internal static Vector2 WaterStep(Vector2 from, Vector2 actual, int width, int height, bool fallThrough,
            out bool waterSurface)
        {
            waterSurface = false;
            // DryCollision checks the liquid surface after solid collision.
            // Limit shared support to the confirmed ordinary-water contact.
            var liquid = Collision.WaterCollision(from, actual, width, height, fallThrough, lavaWalk: false);
            if (liquid.Y == actual.Y) return actual;
            float bottom = from.Y + liquid.Y + height;
            int row = (int)Math.Floor((bottom + .01f) / 16);
            int left = (int)Math.Floor((from.X + liquid.X) / 16);
            int right = (int)Math.Floor((from.X + liquid.X + width - .01f) / 16);
            for (int x = left; x <= right; x++)
            {
                Tile tile = Main.tile[x, row];
                if (tile.liquid > 0 && tile.water() && Math.Abs((row + 1) * 16 - (tile.liquid / 32 * 2 + 2) - bottom) < .1f)
                { waterSurface = true; return liquid; }
            }
            return actual;
        }

        internal static bool CanObserveWetSupport(Player body, CompanionMobilitySnapshot mobility)
        {
            float vertical = body.velocity.Y * body.gravDir;
            return !mobility.GrappleAttached && !mobility.Pulley && !mobility.Track && !mobility.Shimmer && vertical >= 0 && vertical <= 1;
        }

        internal static bool TryOwnerSupport(Player body, out bool supported, out Point? missingCell)
        {
            if (body.pulley || body.stairFall)
            {
                supported = false;
                missingCell = null;
                return true;
            }
            return TryObserveSupport(body, out supported, out missingCell, out _);
        }

    }
}
