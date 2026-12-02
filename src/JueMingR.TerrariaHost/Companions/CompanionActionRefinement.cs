using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // Ready admits the next action. A witness is present only when its
    // predicted endpoint can be used as a physical continuation.
    internal enum CompanionRefinementResult { Pending, Ready, Failed, Unavailable, Unsafe, Unknown, Alternate }

    internal readonly struct CompanionMotionWitness
    {
        internal readonly Vector2 Position, Velocity;
        internal readonly bool Grounded, Valid;
        internal readonly int FlightTicks, RemainingLife;

        internal CompanionMotionWitness(Vector2 position, Vector2 velocity, bool grounded, int flightTicks, int life)
        { Position = position; Velocity = velocity; Grounded = grounded; FlightTicks = flightTicks; RemainingLife = life; Valid = true; }
    }

    // Refine the head of a corridor only. Prediction carries the actual
    // launch velocity and native contact from sample to sample across slices.
    internal sealed class CompanionActionRefinement
    {
        private int ticks, hookType, platformProbe, ledgeProbeOffset, runwaySteps, flightTicks, life, fallStart;
        private Vector2 position, velocity;
        private bool grounded, dropPrepared, dropStairFall, facilityPrepared, runwayReady, checkedFlightEnd, clearedFlightBank;
        private CompanionFallRisk.ReleaseCorridor releaseCorridor;
        internal NavigationTransition Edge { get; private set; }
        internal bool Active { get; private set; }
        internal Vector2 Entry { get; private set; }
        internal CompanionMotionWitness Witness { get; private set; }
        internal int EntryLife => life;
        internal int EntryProtection { get; private set; }
        internal bool FlightLanding { get; private set; }
        internal CompanionFallRisk.ReleaseCorridor FallRelease => releaseCorridor;
        internal float FallOutletX { get; private set; }
        internal Point? UnknownCell { get; private set; }
        internal Vector2? HigherJumpContact { get; private set; }

        internal void Begin(Player body, NavigationTransition edge, bool supported)
        {
            Edge = edge;
            Entry = edge.From;
            Active = true;
            ticks = 0;
            hookType = platformProbe = ledgeProbeOffset = runwaySteps = 0;
            flightTicks = -1;
            life = body.statLife;
            EntryProtection = CompanionFallRisk.ProtectionKey(body);
            dropPrepared = facilityPrepared = false;
            runwayReady = false;
            checkedFlightEnd = clearedFlightBank = FlightLanding = false;
            releaseCorridor = default;
            FallOutletX = edge.To.X;
            Witness = default;
            UnknownCell = null;
            HigherJumpContact = null;
            Vector2 actual = CompanionNativeContact.Feet(body);
            bool runningJump = edge.Detail == NavigationTraversalDetail.RunningJump;
            bool near = CompanionMotionAction.Near(actual, edge.From, runningJump ? 26f : 10f, 14f);
            position = near ? body.position : CompanionNativeContact.TopLeft(body, edge.From);
            velocity = near ? body.velocity : Vector2.Zero;
            dropStairFall = near && body.stairFall;
            grounded = supported;
            fallStart = supported ? (int)(position.Y / 16f) : body.fallStart;
        }

        internal void Reset() => Active = false;

        private CompanionRefinementResult BlockedSweep(Player body, Vector2 velocity, bool known)
        {
            if (known) return CompanionRefinementResult.Failed;
            UnknownCell = CompanionNativeContact.FirstUnknownFootprint(body, position, velocity);
            return CompanionRefinementResult.Unknown;
        }

        internal CompanionRefinementResult Advance(Player body, CompanionMobilitySnapshot state, NavigationBudget budget)
        {
            if (flightTicks < 0) flightTicks = CompanionMotionProfile.Read(body, state, grounded).FlightTicks;
            if (Edge.Kind == NavigationAction.Drop || Edge.Kind == NavigationAction.PlatformDrop)
                return RefineDrop(body, state, budget);
            if (Edge.Kind == NavigationAction.Hook)
            {
                var center = position + body.Size * .5f;
                var anchor = CompanionMotionAction.TileCenter(Edge.ExitTile);
                float distance = Vector2.Distance(center, anchor);
                if (state.HookRange < distance || state.HookType <= 0) return CompanionRefinementResult.Failed;
                if (hookType != state.HookType)
                {
                    if (!budget.TryTiles(1)) return CompanionRefinementResult.Pending;
                    if (!CompanionMobilityGeometry.HookAnchorAt(body, center, anchor, state.HookType, state.HookRange, swept: false))
                        return CompanionRefinementResult.Failed;
                    hookType = state.HookType;
                    ticks = 0;
                }
                // Each segment pays its own work. A long hook stays pending
                // across small slices; the hand stage rechecks the real ray.
                while (ticks * 6f < distance)
                {
                    if (!budget.TryTiles(20) || !budget.TryPredict()) return CompanionRefinementResult.Pending;
                    if (!CompanionMobilityGeometry.HookSweepStep(body, center, anchor, hookType, distance, ticks * 6f))
                        return CompanionRefinementResult.Failed;
                    ticks++;
                }
                return CompanionRefinementResult.Ready;
            }
            if (Edge.Kind == NavigationAction.Hoik)
            {
                if (!budget.TryPredict() || !budget.TryTiles(40)) return CompanionRefinementResult.Pending;
                return CompanionHoikContact.Matches(body, Edge.From, Edge.To) ? CompanionRefinementResult.Ready : CompanionRefinementResult.Failed;
            }
            if (Edge.Kind == NavigationAction.Door) return RefineDoor(body, state, budget);
            if (Edge.Kind == NavigationAction.Facility) return RefineFacility(body, state, budget);
            if (Edge.Kind == NavigationAction.Mount) return RefineMount(body, state, budget);
            if (Edge.Kind == NavigationAction.Swim && state.Wet && (position.Y - CompanionNativeContact.TopLeft(body, Edge.To).Y) *
                body.gravDir > 10f && (Math.Abs(Edge.To.X - Edge.From.X) < 8f || !grounded) &&
                !CompanionMotionAction.CanClimbWater(state, grounded)) return CompanionRefinementResult.Unavailable;
            if (Edge.Kind != NavigationAction.Jump && Edge.Kind != NavigationAction.Flight)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                return CompanionRefinementResult.Ready;
            }
            return RefineAscent(body, state, budget, Edge.Kind == NavigationAction.Flight);
        }

        private CompanionRefinementResult RefineMount(Player body, CompanionMobilitySnapshot state, NavigationBudget budget)
        {
            var choice = Edge.MountChoice;
            if (!choice.SourceCurrent(body) || body.gravDir < 0 || state.Controlled || body.noItems || body.cursed ||
                body.mount.Active && body.mount.Type != choice.Type) return CompanionRefinementResult.Unavailable;
            if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
            Vector2 resized = position + new Vector2((body.width - choice.Width) * .5f, body.height - choice.Height);
            UnknownCell = CompanionMobilityGeometry.FirstUnknownTile(resized, resized + new Vector2(choice.Width, choice.Height));
            if (UnknownCell.HasValue)
                return CompanionRefinementResult.Unknown;
            if (!CompanionMobilityGeometry.BodyFits(resized, choice.Width, choice.Height) ||
                CompanionFallRisk.OutsideModeledLiquid(body, resized, choice.Width, choice.Height))
                return CompanionRefinementResult.Failed;
            // The selected item's actual use owns the new body. It can be
            // tried at this inlet, but cannot forecast an active mount
            // or award flight reserves before the native receipt.
            return CompanionRefinementResult.Ready;
        }

        private CompanionRefinementResult RefineFacility(Player body, CompanionMobilitySnapshot state, NavigationBudget budget)
        {
            var arrival = CompanionNativeContact.TopLeft(body, Edge.To);
            if (!facilityPrepared)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                UnknownCell = CompanionMobilityGeometry.FirstUnknownTile(arrival, arrival + body.Size);
                if (UnknownCell.HasValue) return CompanionRefinementResult.Unknown;
                if (!CompanionMobilityGeometry.ClearBody(arrival, body.width, body.height) || Hazard(body, arrival))
                    return CompanionRefinementResult.Failed;
                position = arrival;
                if (Edge.Detail != NavigationTraversalDetail.Portal) velocity = Vector2.Zero;
                facilityPrepared = true;
                if (CompanionNativeContact.Supported(body, arrival)) return Ready(body, state, position, velocity, true);
                // A pylon's real entry point can be a small distance above
                // the destination support. Prove the passive landing before
                // passing a grounded witness to the next Walk.
                if (Edge.Detail != NavigationTraversalDetail.Pylon) return Ready(body, state, position, velocity, false);
            }
            int gravity = Math.Sign(body.gravDir);
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            while (ticks < 16 && Math.Abs(position.Y - arrival.Y) <= 24f)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                var move = new Vector2(0, velocity.Y + gravity * Math.Max(.05f, body.gravity));
                if (!CompanionNativeContact.TryMove(body, position, move, contact, false, out var step))
                    return BlockedSweep(body, move, step.Known);
                if (Hazard(body, step.Position)) return CompanionRefinementResult.Failed;
                position = step.Position;
                velocity = step.Velocity;
                ticks++;
                if (step.Ground) return Ready(body, state, position, velocity, true);
            }
            return Ready(body, state, position, velocity, false);
        }

        private CompanionRefinementResult RefineAscent(Player body, CompanionMobilitySnapshot state, NavigationBudget budget,
            bool flight, bool throughDoor = false, bool hatch = false)
        {
            int gravity = body.gravDir < 0 ? -1 : 1;
            float rise = (Edge.From.Y - Edge.To.Y) * gravity;
            float horizontal = Edge.To.X - Edge.From.X;
            var destination = CompanionNativeContact.TopLeft(body, Edge.To);
            bool wing = CompanionMotionProfile.Wings(state), poweredMount = CompanionMotionProfile.MountFlight(state);
            bool carpet = !wing && !state.RocketAvailable && !poweredMount &&
                (state.CarpetReady || state.CarpetAvailable && grounded || state.CarpetTime > 0);
            bool hover = flight && (state.WingHover && wing || state.MountHover);
            float acceleration = CompanionMotionProfile.HorizontalAcceleration(body, state, true, hover);
            float speed = Math.Max(2f, CompanionMotionProfile.HorizontalSpeed(body, state, true, hover));
            float pull = Math.Max(.05f, body.gravity);
            float jump = Math.Max(3f, state.JumpSpeed);
            int duration = Math.Max(1, state.JumpHeight);
            if (flight && !CompanionMotionProfile.CanFly(state) && !carpet) return CompanionRefinementResult.Unavailable;
            bool runningJump = Edge.Detail == NavigationTraversalDetail.RunningJump;
            if (runningJump && !runwayReady)
            {
                var runway = RefineRunway(body, state, budget, Math.Sign(horizontal), gravity);
                if (runway != CompanionRefinementResult.Ready) return runway;
                runwayReady = true;
            }
            if (flight && !hatch && !checkedFlightEnd)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                FlightLanding = CompanionNativeContact.Supported(body, destination);
                checkedFlightEnd = true;
            }
            bool bank = FlightLanding && !carpet;
            bool landingRequired = carpet || bank || !flight && !hatch;
            bool climbsToOutlet = flight && !landingRequired && !hatch && rise > 8f;
            float climbTolerance = climbsToOutlet ? CompanionMotionAction.FlightClimbTolerance : 10f;
            int horizon = carpet ? Math.Min(240, (int)Math.Ceiling(Math.Abs(horizontal) / speed + speed / acceleration +
                Math.Sqrt(2f * (Math.Abs(rise) + jump * duration + jump * jump / (2f * pull)) / pull)) + duration + 8) : 85;
            if (!flight)
            {
                // Native low gravity can keep a successful jump above the
                // receiving plane beyond the old fixed simulation horizon.
                // Budget still applies to each swept update, including the
                // actual downward contact and health check.
                float belowHold = Math.Max(0f, jump * duration - rise);
                int landingTime = duration + 8 +
                    (int)Math.Ceiling((jump + Math.Sqrt(jump * jump + 2f * pull * belowHold)) / pull);
                horizon = Math.Min(240, Math.Max(horizon, landingTime));
            }

            while (ticks < horizon)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                float x = destination.X - position.X;
                float y = (destination.Y - position.Y) * gravity;
                int direction = Math.Sign(x);
                float vx = MathHelper.Clamp(velocity.X + direction * acceleration, -speed, speed);
                float vy = velocity.Y * gravity;
                if (flight)
                {
                    // For a real bank, first get the whole foot above the
                    // contact plane, then release lift to verify landing.
                    // An air approach's hover band would otherwise stop just
                    // below the overhang, where no next Walk can attach.
                    if (bank && y >= CompanionMotionAction.FlightBankClearance) clearedFlightBank = true;
                    bool hasFuel = flightTicks > 0;
                    if (grounded && (carpet && ticks < duration || (hatch ? ticks < duration : ticks == 0) && rise > 8)) vy = -jump;
                    else if (hasFuel && (bank ? !clearedFlightBank : y < -climbTolerance) && (wing || state.RocketAvailable || poweredMount))
                    {
                        vy = Math.Max(-jump * 1.5f, vy - pull);
                        flightTicks--;
                    }
                    else if (!bank && hasFuel && hover && Math.Abs(y) <= 10f)
                    {
                        vy = MathHelper.Clamp(y * .2f, -2f, 2f);
                        flightTicks--;
                    }
                    else if (hasFuel && carpet && Math.Abs(x) > 10f && vy >= -pull)
                    {
                        // Native CarpetMovement consumes one tick while
                        // holding its vertical velocity against gravity.
                        vy = 0;
                        flightTicks--;
                    }
                    else vy = Math.Min(Math.Max(2f, state.MaxFallSpeed), vy + pull);
                }
                else if (ticks < duration) vy = -jump;
                else if (state.ExtraJumps > 0 && vy >= 0 && y < -10 && ticks < duration * 2 + 15) vy = -jump;
                else vy = Math.Min(Math.Max(2f, state.MaxFallSpeed), vy + pull);
                ticks++;

                if (Math.Abs(x) < Math.Abs(vx) + 2f) vx = MathHelper.Clamp(x, -speed, speed);
                var move = new Vector2(vx, vy * gravity);
                bool clear = CompanionNativeContact.TryMove(body, position, move,
                    CompanionNativeContact.PlatformContact.Native(body, false, false), false, out var result, throughDoor);
                if (!clear) return BlockedSweep(body, move, result.Known);
                if (!Hazard(body, result.Position))
                {
                    position = result.Position;
                    velocity = result.Velocity;
                    if (vy < 0f && !flight) fallStart = (int)(position.Y / 16f);
                    bool reached = CompanionMotionAction.Near(position, destination, flight ? 22f : 15f, flight ? 20f : 17f) &&
                        (!hatch || position.Y + body.height < Edge.EntryTile.Y * 16 - 4f);
                    if (reached && result.Ground)
                        return Ready(body, state, position, velocity, true, CompanionFallRisk.LandingFallLoss(body, position, fallStart));
                    if (reached && !landingRequired && (!climbsToOutlet || (position.Y - destination.Y) * gravity <= climbTolerance) &&
                        (flight && flightTicks > 2 || hatch && !flight))
                        return Ready(body, state, position, velocity, false);
                }
                else return CompanionRefinementResult.Failed;
                if (result.Ground && ticks > duration && !flight)
                {
                    if (!hatch && rise > 16f && Math.Abs(position.X - destination.X) <= 15f &&
                        (destination.Y - position.Y) * gravity > 17f)
                    {
                        // Full native jump input may catch a higher platform
                        // in the same column. The route decides whether this
                        // proved support can replace the planned contact.
                        HigherJumpContact = position + new Vector2(body.width * .5f, gravity > 0 ? body.height : 0f);
                        var received = Ready(body, state, position, velocity, true,
                            CompanionFallRisk.LandingFallLoss(body, position, fallStart));
                        return received == CompanionRefinementResult.Ready ? CompanionRefinementResult.Alternate : received;
                    }
                    return CompanionRefinementResult.Failed;
                }
                // A short vertical launch intentionally waits for its first
                // clearing sample; a ceiling cannot be declared a new inlet.
                if (Math.Abs(vy) > .4f && result.Velocity.Y == 0f && vy < 0 && Math.Abs(horizontal) <= 12f)
                    return CompanionRefinementResult.Failed;
            }
            return CompanionRefinementResult.Failed;
        }

        private CompanionRefinementResult RefineRunway(Player body, CompanionMobilitySnapshot state, NavigationBudget budget, int direction, int gravity)
        {
            if (!grounded) return CompanionRefinementResult.Failed;
            float launch = Entry.X - body.width * .5f;
            float speed = CompanionMotionProfile.HorizontalSpeed(body, state, false, false);
            float acceleration = CompanionMotionProfile.HorizontalAcceleration(body, state, false, false);
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            while ((launch - position.X) * direction > 2.5f)
            {
                if (runwaySteps >= 32) return CompanionRefinementResult.Failed;
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                float vx = MathHelper.Clamp(velocity.X + direction * acceleration, -speed, speed);
                if (!CompanionNativeContact.TryMove(body, position, new Vector2(vx, Math.Max(.05f, body.gravity) * gravity),
                    contact, true, out var step) || step.Wall || !step.Ground && !CompanionNativeContact.Supported(body, step.Position) ||
                    Hazard(body, step.Position)) return CompanionRefinementResult.Failed;
                position = step.Position;
                velocity = step.Velocity;
                runwaySteps++;
            }
            return velocity.X * direction >= 1.2f ? CompanionRefinementResult.Ready : CompanionRefinementResult.Failed;
        }

        private CompanionRefinementResult Ready(Player body, CompanionMobilitySnapshot state, Vector2 exit, Vector2 exitVelocity,
            bool support, int fallLoss = 0)
        {
            if (life <= fallLoss) return CompanionRefinementResult.Unsafe;
            int remaining = flightTicks;
            if (support)
            {
                // Grounded native motion can restore reserves. An airborne
                // witness carries the very same consumed reserve to its exit.
                remaining = CompanionMotionProfile.Read(body, state, true).MaxFlightTicks;
            }
            // Do not borrow possible healing from a future native update.
            // At the real boundary the next action samples the body again.
            Witness = new CompanionMotionWitness(exit, exitVelocity, support, remaining, life - fallLoss);
            return CompanionRefinementResult.Ready;
        }

        private CompanionRefinementResult RefineDoor(Player body, CompanionMobilitySnapshot state, NavigationBudget budget)
        {
            if (!budget.TryTiles(18)) return CompanionRefinementResult.Pending;
            if (!CompanionDoor.TryRead(Edge.EntryTile, out var door)) return CompanionRefinementResult.Failed;
            if (door.Family == CompanionDoorFamily.Trapdoor)
            {
                int passage = Math.Sign(Edge.To.Y - Edge.From.Y);
                if (passage == 0 || !door.Open && !door.SwingClear(passage) && !door.SwingClear(-passage))
                    return CompanionRefinementResult.Failed;
                using (new CompanionDoorCollision.Fixture(door.Open ? Rectangle.Empty : door.Tiles))
                    return passage > 0 ? RefineDrop(body, state, budget, !door.Open, door.Aperture.Bottom + 4) :
                        RefineAscent(body, state, budget, CompanionMotionProfile.CanFly(state), !door.Open, hatch: true);
            }
            int direction = Math.Sign(Edge.To.X - Edge.From.X);
            if (direction == 0 || !door.Open && !door.SwingClear(direction) && !door.SwingClear(-direction))
                return CompanionRefinementResult.Failed;
            bool hovering = Edge.Detail == NavigationTraversalDetail.HoverDoor;
            if (hovering && !CompanionMotionAction.CanHoldDoorHeight(body, state, door))
                return CompanionRefinementResult.Unavailable;
            var exit = CompanionNativeContact.TopLeft(body, Edge.To);
            using (new CompanionDoorCollision.Fixture(door.Open ? Rectangle.Empty : door.Tiles))
            {
                float remaining = (exit.X - position.X) * direction;
                var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
                while (remaining > .05f && ticks < (hovering ? 40 : 18))
                {
                    if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                    float stride = Math.Min(remaining, 4f);
                    var velocity = new Vector2(direction * stride, hovering ? 0f : Math.Max(.05f, body.gravity) * body.gravDir);
                    if (!CompanionNativeContact.TryMove(body, position, velocity, contact, !hovering, out var step, throughDoor: !door.Open) ||
                        step.Wall || Hazard(body, step.Position))
                        return hovering ? BlockedSweep(body, velocity, step.Known) : CompanionRefinementResult.Failed;
                    if (!hovering && !step.Ground && (!CompanionNativeContact.TryMove(body, step.Position,
                            new Vector2(0f, body.gravDir * 2), contact, false, out var support, throughDoor: !door.Open) || !support.Ground))
                        return CompanionRefinementResult.Failed;
                    position = step.Position;
                    remaining = (exit.X - position.X) * direction;
                    ticks++;
                }
                return remaining <= .05f && Math.Abs(exit.Y - position.Y) <= 10f ?
                    Ready(body, state, position, velocity, !hovering) : CompanionRefinementResult.Failed;
            }
        }

        private static bool Hazard(Player body, Vector2 position) =>
            CompanionFallRisk.OutsideModeledLiquid(body, position, body.width, body.height);

        private CompanionRefinementResult RefineDrop(Player body, CompanionMobilitySnapshot state, NavigationBudget budget,
            bool throughDoor = false, float clearTop = float.NegativeInfinity)
        {
            int gravity = body.gravDir < 0 ? -1 : 1;
            bool platform = Edge.Kind == NavigationAction.PlatformDrop;
            bool crossesIntermediate = Edge.Detail == NavigationTraversalDetail.PlatformThrough;
            bool airborneExit = Edge.Detail == NavigationTraversalDetail.AirborneDescent;
            if (airborneExit && !CompanionMotionProfile.CanContinueDescent(body, state)) return CompanionRefinementResult.Unsafe;
            var exit = CompanionNativeContact.TopLeft(body, Edge.To);
            if (!dropPrepared)
            {
                if (platform)
                {
                    var released = FindRelease(body, budget, out var launch);
                    if (released != CompanionRefinementResult.Ready) return released;
                    if (Math.Abs(launch.X - (position.X + body.width * .5f)) > .1f ||
                        Math.Abs(launch.X - Entry.X) > .1f)
                    {
                        Entry = launch;
                        position = CompanionNativeContact.TopLeft(body, launch);
                        velocity = Vector2.Zero;
                        dropStairFall = false;
                    }
                }
                else if (Edge.Kind == NavigationAction.Drop && grounded)
                {
                    var outlet = FindLedgeOutlet(body, gravity, budget);
                    if (outlet != CompanionRefinementResult.Ready) return outlet;
                }
                if (!releaseCorridor.Begin(body, position, exit, FallOutletX - body.width * .5f))
                    return CompanionRefinementResult.Failed;
                dropPrepared = true;
            }
            var dependency = releaseCorridor.Capture(budget);
            if (dependency != CompanionRefinementResult.Ready) return dependency;
            var source = CompanionNativeContact.TopLeft(body, Entry);
            while (ticks < 96)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                float depth = (position.Y - source.Y) * gravity;
                bool airborne = !grounded || depth > .125f;
                int heading = CompanionMotionProfile.DropSteering(body, state, position.X + body.width * .5f,
                    velocity.X, Entry.X, Edge.To.X, FallOutletX, platform, grounded, airborne, depth);
                float run = CompanionMotionProfile.HorizontalSpeed(body, state, airborne, false);
                float accelerate = CompanionMotionProfile.HorizontalAcceleration(body, state, airborne, false);
                // Advance the same signed native input used by the action.
                // Neutral air input retains inertia and slows at half the
                // grounded rate; a subpixel target cannot snap velocity.
                float drag = body.runSlowdown * (airborne ? .5f : 1f);
                float vx = heading == 0 ? Math.Sign(velocity.X) * Math.Max(0f, Math.Abs(velocity.X) - drag) :
                    MathHelper.Clamp(velocity.X + heading * accelerate, -run, run);
                bool pressDown = CompanionNativeContact.DropDown(body, platform, depth, (exit.Y - position.Y) * gravity,
                    velocity.Y * gravity, crossesIntermediate);
                float vy = CompanionNativeContact.DropSpeed(body, velocity.Y * gravity, pressDown) * gravity;
                var contact = CompanionNativeContact.PlatformContact.Native(body, pressDown, dropStairFall);
                var move = new Vector2(vx, vy);
                if (!CompanionNativeContact.TryMove(body, position, move, contact, false, out var step, throughDoor))
                    return BlockedSweep(body, move, step.Known);
                if (Hazard(body, step.Position)) return CompanionRefinementResult.Failed;

                ticks++;
                position = step.Position;
                velocity = step.Velocity;
                dropStairFall = step.StairFall;
                depth = (position.Y - source.Y) * gravity;
                if (step.Ground && (depth > 6f || !grounded && !platform))
                {
                    // Down cannot skip every platform at full falling speed.
                    // Its next native update can release that temporary
                    // contact. An original solid catch still stops the edge.
                    if (crossesIntermediate && pressDown && (exit.Y - position.Y) * gravity > 13f)
                    {
                        if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                        if (CompanionNativeContact.CanReleasePlatform(body, position, Vector2.Zero, dropStairFall))
                        {
                            velocity.Y = 0f;
                            continue;
                        }
                    }
                    releaseCorridor.SetLanding(position);
                    return position.Y > clearTop && CompanionMotionAction.Near(position, exit, 28f, 12f) ?
                        Ready(body, state, position, velocity, true,
                            CompanionFallRisk.LandingFallLoss(body, position, fallStart)) : CompanionRefinementResult.Failed;
                }
                if (airborneExit && !step.Ground && depth > 6f && CompanionMotionAction.Near(position, exit, 12f, 10f))
                    return Ready(body, state, position, velocity, false);
                if ((position.Y - exit.Y) * gravity > 13f || ticks >= 30 && depth <= 6f)
                    return CompanionRefinementResult.Failed;
            }
            return CompanionRefinementResult.Failed;
        }

        private CompanionRefinementResult FindLedgeOutlet(Player body, int gravity, NavigationBudget budget)
        {
            int direction = Edge.DropReleaseDirection;
            if (direction == 0) return CompanionRefinementResult.Failed;
            Vector2 from = CompanionNativeContact.TopLeft(body, Entry);
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            for (; ledgeProbeOffset <= 34; ledgeProbeOffset += 2)
            {
                if (!budget.TryPredict()) return CompanionRefinementResult.Pending;
                var at = from + new Vector2(ledgeProbeOffset * direction, 0);
                if (!CompanionNativeContact.TryMove(body, at, new Vector2(0f, 2f * gravity), contact, false, out var step))
                    return CompanionRefinementResult.Failed;
                if (step.Ground || (step.Position.Y - at.Y) * gravity < 1.5f) continue;
                // A center beyond the edge can still hang from its trailing
                // foot. Prove that the full body has released before steering
                // back toward a closer, verified lower landing.
                FallOutletX = at.X + body.width * .5f;
                return CompanionRefinementResult.Ready;
            }
            return CompanionRefinementResult.Failed;
        }

        private CompanionRefinementResult FindRelease(Player body, NavigationBudget budget, out Vector2 launch)
        {
            launch = Edge.From;
            if (body.gravDir < 0) return CompanionRefinementResult.Unavailable;
            // Use the original collision shapes and Down phase for both a
            // nominal and a shifted inlet. Full tiles would reject a valid
            // toe-width release beside a real slope or half block.
            for (; platformProbe < 9; platformProbe++)
            {
                if (!budget.TryTiles(30) || !budget.TryPredict()) return CompanionRefinementResult.Pending;
                int offset = (platformProbe + 1) / 2 * (platformProbe % 2 == 0 ? 2 : -2);
                var candidate = Edge.From + new Vector2(offset, 0);
                var at = CompanionNativeContact.TopLeft(body, candidate);
                if (!CompanionNativeContact.CanReleasePlatform(body, at, Vector2.Zero, false)) continue;
                launch = candidate;
                return CompanionRefinementResult.Ready;
            }
            return CompanionRefinementResult.Failed;
        }
    }
}
