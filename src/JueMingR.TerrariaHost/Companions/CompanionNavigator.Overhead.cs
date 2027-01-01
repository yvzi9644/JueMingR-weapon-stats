using System;
using JueMingR.Features.Companions;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;

using static JueMingR.TerrariaHost.Companions.CompanionTravelGeometry;

namespace JueMingR.TerrariaHost.Companions
{
    internal partial struct CompanionMotionProbe
    {
        // Only the current ascent can own inputs. Its last departure survives a
        // switch from work to Follow so a safe return to the same floor does
        // not qualify the same failed shot again. ResetPosition drops both.
        internal struct Overhead
        {
            internal bool Active, Failed;
            internal Vector2 Anchor, Origin;
            internal Vector2? HandGoal;
            internal Rectangle HandReach;
            internal Point HandFloor;
            internal int Type, Side, Release, Terrain, Wings, ExtraJumps;
            internal uint Started, Issued;
            internal float LaunchX, ReleaseY, Lift;
            internal bool Rising, FinishOnWings, SkipMiss;
        }

        // Construction may protect this one tile while the approach is
        // actually running, even before the projectile exists.
        internal Point? ReservedHook => overhead.Active && Main.GameUpdateCount - overhead.Issued <= 1
            ? overhead.Anchor.ToTileCoordinates() : (Point?)null;
        internal const int OverheadBudget = 512;

        // Player.GetGrapplingForces, ordinary centre-seeking hooks only.
        // This estimate ranks launch positions. Only the live vanilla call
        // below can supply the impulse for the actual Jump+Down release.
        private static float PullSpeed(int type)
        {
            switch (type)
            {
                case 315: return 14f;
                case 73: case 74: return 12.5f;
                case 487: return 12f;
                case 646: case 647: case 648: case 649: return 16f;
                default: return 11f;
            }
        }

        private static int LipTerrain(Point tile)
        {
            int key = 0;
            // A 20 px body passing beside the anchor needs both adjacent
            // columns. Opening the outer one can make the same shot viable.
            for (int side = -2; side <= 2; side++)
                for (int row = tile.Y - 1; row <= tile.Y + 1; row++)
                {
                    int x=tile.X+side;
                    int kind=CompanionRouteGrid.Classify(x,row);
                    if (kind==CompanionRouteGrid.Solid || kind==CompanionRouteGrid.Platform)
                    {
                        var cell=Main.tile[x,row];
                        kind+=4*(cell.slope()+(cell.halfBrick() ? 8 : 0));
                    }
                    key=unchecked(key*67+kind);
                }
            return key;
        }

        // The actor and its support can be wider than the hook. If the
        // vertical pull would clip a diagonal, try one takeoff on either
        // side. A real sweep and a supported walk still have to fit.
        private bool PlanHangingPull(Player body,in CompanionMobilitySnapshot state)
        {
            if (CompanionMobilityGeometry.HookAnchor(body,overhead.Anchor,state.HookType,state.HookRange,true))
                return true;
            float height=body.Center.Y-overhead.Anchor.Y;
            float offset=height*Math.Max(4,body.width*.5f-6)/(8+body.height*.5f);
            for (int i=0;i<3;i++)
            {
                var start=new Vector2(overhead.Anchor.X+(i==0 ? 0 : i==1 ? offset : -offset),body.Center.Y);
                float walk=start.X-body.Center.X;
                if (Math.Abs(walk)<1 || !DirectApproach(body,walk,32) ||
                    !ExitStrip(body,body.position,body.position+new Vector2(walk,0),true) ||
                    !CompanionMobilityGeometry.HookAnchorAt(body,start,overhead.Anchor,state.HookType,state.HookRange,true))
                    continue;
                overhead.LaunchX=start.X;
                return true;
            }
            return false;
        }

        // Propose a supported launch. Only the selector sees other capabilities.
        internal bool TryPlanOverhead(Player body, CompanionMobilityState native, float dx, float rise, Rectangle reach)
        {
            var state = native.Observed;
            if (!leg.supported || leg.committed || state.HookRange <= 0f || body.mount.Active || state.Wet ||
                state.Pulley || body.gravDir != 1 || state.GrappleAttached || state.GrappleInFlight ||
                body.noItems || body.cursed || HookPull.At == null ||
                native.AwaitingEquipmentObservation || state.DashActive || state.RunSlowdown <= 0f ||
                leg.routed || leg.routeMissing.HasValue || leg.missingContact.HasValue || native.Result == CompanionMobilityResult.Started ||
                Math.Abs(body.velocity.X) > .1f || Math.Abs(dx) > RouteGoalShift ||
                rise < LiftHeight || rise < CompanionRouteGrid.JumpRise(state) ||
                rise > state.HookRange + body.height + ExitRows * 16f ||
                CompanionZoneMotion.AtFeet(body, leg.lastGoal)) return false;

            // A real landing can straddle an edge with its centre over air.
            // Try the centre first, then only tiles overlapping the same
            // footprint as the reserved landing. Keep the navigation goal.
            int middle = (int)(leg.lastGoal.X / 16f), y = (int)Math.Round(leg.lastGoal.Y / 16f);
            // A thick deck may already provide a grip below the intended
            // stand. Try the support row of a single high placement only
            // after the normal deck candidates, within the same footprint.
            bool under = reach.Width > 0 && body.Top.Y > reach.Bottom && !leg.hanging && !state.WingAbilities &&
                CanClimbPlatform(body, state) && rise <= (25 + body.extraFall) * 16;
            for (int probe=0;probe<(under ? 9 : 6);probe++)
            {
                int x = middle + (probe%3 == 0 ? 0 : probe%3 == 1 ? -1 : 1);
                bool hand = probe >= 6;
                int row = hand ? reach.Center.Y / 16 + 1 : y + probe/3;
                if (hand && (Math.Abs(x - reach.Center.X / 16) > 1 || row < y || row > y + (body.height + 15) / 16 ||
                    (row + 1) * 16 >= reach.Bottom)) continue;
                if (x*16 >= leg.lastGoal.X+body.width*.5f || (x+1)*16 <= leg.lastGoal.X-body.width*.5f) continue;
                AgilityCells++;
                if (!CompanionMobilityGeometry.Known(x, row)) return false;
                var tile = Main.tile[x, row];
                if (!tile.nactive() || !Main.tileSolid[tile.type]) continue;
                // Navigation aims at the usable upper surface, but the
                // worker has identified its lower face as the first hit.
                if (leg.hanging && leg.anchor != new Point(x, row) ||
                    probe<3 && leg.anchor == new Point(x, row + 1)) continue;
                // Vanilla can attach to a platform. Only the exact work
                // tile may use this direct pull: it is not a solid lip for
                // the turn-over forecast or an ordinary follow destination.
                bool platform=Main.tileSolidTop[tile.type];
                if (platform && (tile.type!=Terraria.ID.TileID.Platforms ||
                    leg.anchor != new Point(x, row))) continue;
                var anchor = new Vector2(x * 16 + 8, row * 16 + 8);
                bool needsLift = body.Center.Y - anchor.Y > state.HookRange;
                if (hand && (needsLift || platform || tile.halfBrick() || tile.slope() != 0 ||
                    !CompanionMobilityGeometry.TransportSpace(new Vector2(anchor.X - body.width * .5f, anchor.Y + 8),
                        body.width, body.height) ||
                    !CompanionMobilityGeometry.HookAnchor(body, anchor, state.HookType, state.HookRange, true))) continue;
                // A lateral working approach within one jump of the wing
                // apex can still use a closer airborne handoff. Widen the
                // departure search only for a genuinely longer ascent.
                if (!hand && !leg.hanging && Math.Abs(dx) > GoalShift && (!needsLift || CanFly(body, native) &&
                    body.Center.Y - anchor.Y <= LaunchHeight(body, native) + CompanionRouteGrid.JumpRise(state))) continue;
                if (needsLift && (platform || tile.halfBrick() || tile.slope() != 0 || !CanReachLaunch(body, native, anchor))) continue;
                int terrain = LipTerrain(new Point(x, row));
                if (overhead.Failed && overhead.Type == state.HookType && overhead.Anchor == anchor && overhead.Terrain == terrain &&
                    (overhead.Lift == 0 || overhead.Wings == state.Wings && overhead.ExtraJumps == state.ExtraJumps &&
                        overhead.Lift == LaunchHeight(body, native) && Main.GameUpdateCount - overhead.Issued < ReplanWindow) &&
                    Math.Abs(overhead.Origin.Y - body.Center.Y) < 16f &&
                    Math.Abs(overhead.Origin.X - body.Center.X) <= GoalShift) return false;

                overhead = new Overhead { Anchor = anchor, Origin = body.Center, Type = state.HookType,
                    Wings = state.Wings, ExtraJumps = state.ExtraJumps, Started = Main.GameUpdateCount,
                    Issued = Main.GameUpdateCount, Terrain = terrain };
                overheadShot = 0;
                if (hand)
                {
                    overhead.HandGoal = leg.lastGoal;
                    overhead.HandReach = reach;
                    overhead.LaunchX = body.Center.X;
                    return true;
                }
                if (needsLift)
                {
                    if (PlanLift(body, native)) return true;
                    continue;
                }
                if (!leg.hanging && !platform && CanClimbPlatform(body, state) && !tile.halfBrick() && tile.slope() == 0 && PlanOverhead(body, state))
                {
                    // Do not turn away from a new work stand if a normal full
                    // jump towards it can reach the hand and step onto the lip.
                    // If the selector makes no progress the hook remains eligible.
                    if (under && leg.NoProgressFrames == 0 && dx * (overhead.LaunchX - body.Center.X) < 0 &&
                        rise <= CompanionRouteGrid.JumpRise(state) + 16f && JumpToWork(body, state, reach, Math.Sign(dx)))
                        return false;
                    return true;
                }

                // A closed shaft still permits a direct pull to its lip,
                // e.g. to reach a moving owner. Do not commit to a shaft
                // whose only known return would cost life.
                overhead.Side = 0;
                overhead.LaunchX = body.Center.X;
                if (rise > (25 + body.extraFall) * 16f && !SmartFallCapabilities.FallImmune(body) ||
                    leg.anchor == new Point(x, row) && !PlanHangingPull(body,state))
                {
                    overhead.Active = false;
                    overhead.Failed = true;
                    return false;
                }
                return true;
            }
            return false;
        }

        // Compare one ordinary arc within the remaining hook budget. This
        // predicts eligibility only. The selector owns movement, and the live
        // work check still owns reach, clearance and the actual press.
        private bool JumpToWork(Player body, in CompanionMobilitySnapshot state, Rectangle reach, int side)
        {
            var shape = CompanionMotionBody.ForNavigator(body, state);
            shape.ObserveSticky(body);
            var pose = new CompanionMotionState { Position = body.position, Velocity = body.velocity,
                Jump = body.jump, ReleaseJump = body.releaseJump, StairFall = body.stairFall,
                FallStart = (int)(body.position.Y / 16f) };
            // Match the selector's release step on the first supported frame.
            bool settle = Math.Abs(pose.Velocity.Y) > .01f;
            if (settle) pose.Velocity.Y = 0;
            int release = settle || !pose.ReleaseJump ? 1 : 0;
            bool reached = false;
            // A side brush can hurt before step-up. Check the full sweep
            // with the shared contact budget, including the release step.
            Rectangle clear = default;
            for (int i = 0; i < ReleaseHorizon && OverheadSteps < OverheadBudget; i++)
            {
                var from = pose.Position;
                var input = new CompanionMotionInput(side < 0, side > 0, i >= release, false, false);
                OverheadSteps++;
                if (!CompanionMotionForecast.Step(shape, input, ref pose, out _, out bool ground) ||
                    !DryBankStep(body, from, pose.Position, ref clear) ||
                    Hazard(body, pose.Position) || CompanionZoneMotion.Enters(body, from, pose.Position)) return false;
                if (i < release) continue;
                reached |= new Rectangle((int)pose.Position.X, (int)pose.Position.Y, body.width, body.height).Intersects(reach);
                if (!ground) continue;
                var feet = pose.Position + new Vector2(body.width * .5f, body.height);
                return reached && Math.Abs(feet.X - leg.lastGoal.X) <= body.width * .5f &&
                    Math.Abs(feet.Y - leg.lastGoal.Y) <= 1f && CompanionNativeContact.Supported(body, pose.Position);
            }
            return false;
        }

        // The narrow arc uses outward acceleration to brake the pull. A
        // slower hook can instead approach the corner on a wider diagonal
        // and slide up its side. Test both mirrors and only a few release
        // steps near the earliest possible apex, once per new departure.
        private bool PlanOverhead(Player body, in CompanionMobilitySnapshot state)
        {
            float h = body.Center.Y - overhead.Anchor.Y;
            float shoulder = 8f + body.width * .5f, head = 8f + body.height * .5f;
            if (h <= head || state.Gravity <= 0f) return false;
            int near = body.Center.X < overhead.Anchor.X ? -1 : 1;
            for (int i = 0; i < 4 && OverheadSteps < OverheadBudget; i++)
            {
                int side = (i & 1) == 0 ? near : -near;
                float offset = i < 2 ? h * shoulder / (head + body.height) : h * (shoulder + Deviation) / head;
                var start = new Vector2(overhead.Anchor.X + side * offset, body.Center.Y);
                float walk = start.X - body.Center.X;
                if (Math.Abs(walk) > 32 * 12 || !ExitStrip(body, body.position, body.position + new Vector2(walk, 0), true) ||
                    !DirectApproach(body, walk, 32) ||
                    !CompanionMobilityGeometry.HookAnchorAt(body, start, overhead.Anchor, state.HookType, state.HookRange, true))
                    continue;
                overhead.Side = side;
                if (!PlanRelease(body, state, start)) continue;
                overhead.LaunchX = start.X;
                return true;
            }
            return false;
        }

        // Ground and airborne shots share one prediction. An airborne shot
        // starts the pull at the expected body pose on latch, not on launch.
        private bool PlanRelease(Player body, in CompanionMobilitySnapshot state, Vector2 start)
        {
            float h = start.Y - overhead.Anchor.Y, head = 8f + body.height * .5f;
            if (h <= head || state.Gravity <= 0f) return false;
            var pull = Vector2.Normalize(overhead.Anchor - start) * PullSpeed(state.HookType);
            float coast = CompanionStepSelector.RestDrift(-pull.Y - .01f, state.Gravity);
            int first = Math.Max(1, (int)Math.Ceiling((h + head - coast) / -pull.Y) - 1);
            for (int n = first; n < first + 5 && OverheadSteps < OverheadBudget; n++)
            {
                var center = start + n * pull;
                if (center.Y + pull.Y < overhead.Anchor.Y + head) break;
                if (!OverheadLanding(body, state, center, pull)) continue;
                overhead.ReleaseY = center.Y;
                return true;
            }
            // A safe turn can also deliver a body alongside the deck.
            // Only the actual attachment may confirm enough reserve to finish.
            if (overhead.Rising && state.WingAbilities)
            {
                for (int n = first; n >= Math.Max(1, first - 4) && OverheadSteps < OverheadBudget; n--)
                {
                    var center = start + n * pull;
                    if (!OverheadLanding(body, state, center, pull, true)) continue;
                    overhead.FinishOnWings = true;
                    overhead.ReleaseY = center.Y;
                    return true;
                }
            }
            return false;
        }

        private int EdgeMove(Player body, Vector2 position, Vector2 velocity)
        {
            return CompanionMovementPrediction.EdgeAxis(overhead.Side,position.Y-overhead.Anchor.Y,velocity.Y,
                overhead.Anchor.X-(position.X+body.width*.5f),
                CompanionStepSelector.RestDrift(velocity.X,body.runSlowdown*.5f));
        }

        // Use exactly the same input rule for prediction and playback. The
        // release frame itself retains the hook impulse; normal air controls
        // start one Update later. A ceiling contact or the old floor cannot
        // complete this action. Release storage is shared with rescue; only
        // one of the two can own the live hook and the matching receipt.
        private bool OverheadLanding(Player body, in CompanionMobilitySnapshot state, Vector2 center, Vector2 pull, bool toWings = false)
        {
            pull.Y += .01f;
            Vector2 from = center - body.Size * .5f;
            if (pull.LengthSquared() > 256f || !CompanionNativeContact.TryMove(body, from, pull,
                new CompanionNativeContact.PlatformContact(true, false, true), false, out var first) ||
                first.Ground || Hazard(body, first.Position) || CompanionZoneMotion.Enters(body, from, first.Position)) return false;
            if (releasePreview == null) releasePreview = new Vector2[ReleaseHorizon];
            var shape = CompanionMotionBody.ForNavigator(body, state);
            shape.Grapple = -1;
            var pose = new CompanionMotionState { Position = first.Position, Velocity = first.Velocity, StairFall = first.StairFall };
            float deck = overhead.Anchor.Y - 8 - body.height, apex = from.Y;
            for (int i = 0; i < ReleaseHorizon && OverheadSteps < OverheadBudget; i++)
            {
                releasePreview[i] = pose.Position;
                int move = EdgeMove(body, pose.Position, pose.Velocity);
                var input = new CompanionMotionInput(move < 0, move > 0, false, false, false);
                OverheadSteps++;
                if (!CompanionMotionForecast.Step(shape, input, ref pose, out _, out bool ground) ||
                    Hazard(body, pose.Position) || CompanionZoneMotion.Enters(body, releasePreview[i], pose.Position)) return false;
                apex = Math.Min(apex, pose.Position.Y);
                if (toWings && pose.Velocity.Y < 0 && Math.Abs(pose.Velocity.X) <= state.RunSlowdown &&
                    pose.Position.Y - deck > 0 && !ground &&
                    CanTurnAbove(body, state, pose.Position, pose.Velocity,
                        overheadShot == 0 ? state.WingTimeMax : state.WingTime))
                {
                    previewLength = i + 1;
                    previewDirection = 0;
                    previewDown = true;
                    return true;
                }
                if (pose.Velocity.Y >= 0f && pose.Position.Y > deck + 1f) return false;
                if (!ground) continue;
                float stop = pose.Position.X + body.width * .5f + CompanionStepSelector.RestDrift(pose.Velocity.X, body.runSlowdown);
                if (Math.Abs(pose.Position.Y - deck) > 1f || Math.Abs(stop - overhead.Anchor.X) >= body.width * .5f + 7 ||
                    !CompanionNativeContact.TryMove(body, pose.Position, Vector2.UnitY,
                        CompanionNativeContact.PlatformContact.Geometry(true), false, out var floor) || !floor.Ground ||
                    SmartFallDecision.Risk(pose.Position.Y, (int)(apex / 16f), 1f, body.extraFall, 0, 1f,
                        body.stoned, SmartFallCapabilities.FallImmune(body), false, 1f)) return false;
                previewLength = i + 1;
                previewDirection = 0;
                previewDown = true;
                return true;
            }
            return false;
        }

        // Only the live hand can spend a block. The forecast asks for
        // a neutral arc within reach and a dry, harmless landing.
        private bool PreviewHandDrop(Player body, in CompanionMobilitySnapshot state, Vector2 pull, Vector2 from, bool record) =>
            PreviewRelease(body, state, pull, down: true, preferToward: false, record: record,
                supportX: null, ledge: null, handRelease: from);

        // A clear hook ray can still pull the body into a damaging face.
        // Check the ascent before firing, then repeat the drop preview at
        // the actual release pose with the native impulse.
        private bool HandPullSafe(Player body, in CompanionMobilitySnapshot state)
        {
            var pull = Vector2.Normalize(overhead.Anchor - body.Center) * PullSpeed(state.HookType);
            if (pull.Y >= 0) return false;
            float under = overhead.Anchor.Y + 8 - 2 * pull.Y;
            float air = CompanionStepSelector.RestDrift(-pull.Y - .01f, state.Gravity);
            // RestDrift excludes the release step. Keep that step as the
            // margin inside hand range, then verify the actual arc below.
            float top = overhead.HandReach.Bottom + air;
            var earlier = body.position;
            var from = body.position;
            Rectangle clear = default;
            while (from.Y > under)
            {
                if (OverheadSteps >= OverheadBudget) return false;
                OverheadSteps++;
                var next = from + pull;
                if (!DryBankStep(body, from, next, ref clear) ||
                    CompanionZoneMotion.Enters(body, from, next)) break;
                if (from.Y > top) earlier = next;
                from = next;
            }
            if (from.Y <= under && PreviewHandDrop(body, state, pull, from, record: false))
            {
                overhead.ReleaseY = under;
                return true;
            }
            // Let air friction brake the horizontal motion sooner if a
            // full pull would coast past the last safe surface. A shorter
            // pull still owes both a real hand window and a clean drop.
            if (top <= under || earlier.Y > top) return false;
            overhead.ReleaseY = top;
            return PreviewHandDrop(body, state, pull, earlier, record: false);
        }

        private bool PullInput(Player body, CompanionMobilityState native, uint now,
            ref MotionSuggestion frame)
        {
            var state = native.Observed;
            Point tile = overhead.Anchor.ToTileCoordinates();
            if (!leg.equipmentTravel || leg.leavingZone || state.Pulley || state.Wet || state.DashActive ||
                body.mount.Active || body.gravDir != 1 || native.AwaitingEquipmentObservation ||
                now - overhead.Issued > 1 || now - overhead.Started > ReplanWindow ||
                (overhead.HandGoal.HasValue ? leg.lastGoal != overhead.HandGoal :
                    Math.Abs(leg.lastGoal.X - overhead.Anchor.X) > GoalShift || Math.Abs(leg.lastGoal.Y - overhead.Anchor.Y) > GoalShift) ||
                !CompanionMobilityGeometry.Known(tile.X, tile.Y) ||
                !Main.tile[tile.X, tile.Y].nactive()) return false;

            // Released arcs have one owner and cannot reach this branch.
            if (overhead.Release!=0) throw new InvalidOperationException("release entered the pre-release path");
            var launch = overheadShot == 0 ? new Vector2(overhead.LaunchX - body.width * .5f, body.position.Y) : body.position;
            if (CompanionZoneMotion.Enters(body, launch, overhead.Anchor - body.Size * .5f)) return false;
            if (overheadShot == 0 || leg.retryHookAt == now)
            {
                if (state.GrappleAttached || state.GrappleInFlight || state.HookType != overhead.Type ||
                    body.noItems || body.cursed) return false;
                if (overhead.Rising) return LiftToHook(body, native, ref frame);
                if (!leg.supported || Math.Abs(body.Center.Y - overhead.Origin.Y) > 1f) return false;
                float gap = overhead.LaunchX - body.Center.X;
                float drift = CompanionStepSelector.RestDrift(body.velocity.X, state.RunSlowdown);
                // A sub-tile approach error can change a barely clear arc
                // into a head collision. Coast first, then trim the final
                // offset at walking speed before aiming from the real body.
                // A supported turn must launch from the nearest attainable
                // walking increment. Save the second arc check for the real
                // attached impulse. A hanging pull has no corner to clear.
                float tolerance = overhead.Side != 0 && overhead.Lift == 0 && state.RunAcceleration <= state.RunSlowdown
                    ? Math.Max(.01f, state.RunAcceleration * .5f) : Math.Max(.25f, state.RunAcceleration * 2f);
                if (Math.Abs(gap) > tolerance || Math.Abs(body.velocity.X) > .01f)
                {
                    float brakeBand = Math.Max(tolerance, Math.Abs(body.velocity.X));
                    frame.Move = Math.Abs(gap - drift) > brakeBand ? Math.Sign(gap - drift) : 0;
                    float speed = body.velocity.X + frame.Move * state.RunAcceleration;
                    float brake = speed + CompanionStepSelector.RestDrift(speed, state.RunSlowdown);
                    if (!DirectApproach(body, brake) ||
                        !ExitStrip(body, body.position, body.position + new Vector2(brake, 0), true)) return false;

                }
                else
                {
                    if (overhead.Lift > 0)
                    {
                        if (!CanReachLaunch(body, native, overhead.Anchor) ||
                            !ExitStrip(body, body.position - Vector2.UnitY * overhead.Lift, body.position, false)) return false;
                        // On return compare against the real takeoff, not
                        // the distant start of the walk to this column.
                        overhead.Origin = body.Center;
                        overhead.Rising = frame.Jump = state.ReleaseJump;
                        return true;
                    }
                    // Host hand arbitration must see the request to release
                    // a held attack. A withheld edge is not a failed shot.
                    if (!CompanionMobilityGeometry.HookAnchor(body, overhead.Anchor,
                        state.HookType, state.HookRange, true)) return false;
                    if (overhead.HandGoal.HasValue && !HandPullSafe(body, state)) return false;
                    return AimHook(body, ref frame);
                }
            }
            else
            {
                if (native.Action != CompanionMovementActivation.Hook || native.Sequence != overheadShot ||
                    !native.LiveHook(body) || !native.SourceCurrent(body) || native.Result == CompanionMobilityResult.Rejected)
                    return false;
                if (!state.GrappleInFlight && native.Result != CompanionMobilityResult.Started)
                {
                    if (!native.ReachedHookAnchor(body) || native.Hook.Center.ToTileCoordinates() != tile ||
                        !native.OwnsAttachedHooks(body, out bool directional) || !body.releaseJump) return false;
                    HookPull.At(body, body.Center, out _, out float x, out float y);
                    if (overhead.Side == 0)
                    {
                        // Leave one update to detach before the head hits
                        // the underside. The ordinary airborne hand can only
                        // borrow a fall which needs no steering of its own.
                        if (overhead.HandGoal.HasValue && !directional && y < 0 &&
                            body.Top.Y <= overhead.ReleaseY &&
                            PreviewHandDrop(body, state, new Vector2(x, y), body.position, record: true))
                        {
                            frame.Activation = CompanionMovementActivation.ReleaseHook;
                            frame.Sequence = overhead.Release = leg.nextSequence;
                            frame.Drop = true;
                            return true;
                        }
                        if (y >= 0f || body.Top.Y <= overhead.Anchor.Y + 8 - y)
                        {
                            overhead.Failed = true;
                            return false;
                        }
                    }
                    else if (body.Center.Y <= overhead.ReleaseY - y * .5f)
                    {
                        if (directional || !OverheadLanding(body, state, body.Center, new Vector2(x, y), overhead.FinishOnWings))
                        {
                            overhead.Failed = true;
                            return false;
                        }
                        frame.Activation = CompanionMovementActivation.ReleaseHook;
                        frame.Sequence = overhead.Release = leg.nextSequence;
                        frame.Drop = true;
                    }
                }
            }

            return true;
        }

        // A release acknowledges only detachment. The same verified arc can
        // continue even when a new ability has become available. A substitute
        // has to reach the same surface from the live post-release pose.
        internal AscentStep HookStep(Player body, CompanionMobilityState native, ref MotionSuggestion frame)
        {
            if (overhead.Release == 0)
            {
                MotionSuggestion pull = default;
                if (!PullInput(body, native, Main.GameUpdateCount, ref pull))
                    return new AscentStep { Phase = AscentPhase.Retire };
                frame.Activation = pull.Activation;
                frame.Sequence = pull.Sequence;
                frame.WorldX = pull.WorldX;
                frame.WorldY = pull.WorldY;
                frame.Drop = pull.Drop;
                return new AscentStep { Phase = overheadShot == 0 && !overhead.Rising ? AscentPhase.Approach : AscentPhase.Lift,
                    Axis = pull.Move, Jump = pull.Jump };
            }
            var tile = overhead.Anchor.ToTileCoordinates();
            var state = native.Observed;
            var now = Main.GameUpdateCount;
            var retire = new AscentStep { Phase = AscentPhase.Retire };
            if (!leg.equipmentTravel || leg.leavingZone || state.Pulley || state.Wet || state.DashActive ||
                body.mount.Active || body.gravDir != 1 || native.AwaitingEquipmentObservation ||
                now - overhead.Issued > 1 || now - overhead.Started > ReplanWindow ||
                Math.Abs(leg.lastGoal.X - overhead.Anchor.X) > GoalShift ||
                Math.Abs(leg.lastGoal.Y - overhead.Anchor.Y) > GoalShift ||
                native.Action != CompanionMovementActivation.ReleaseHook || native.Sequence != overhead.Release ||
                native.Result == CompanionMobilityResult.Rejected) return retire;

            bool known = CompanionMobilityGeometry.Known(tile.X, tile.Y);
            if (!known || native.Result != CompanionMobilityResult.Completed)
            {
                if (!known) awaitingCell = tile;
                if (releaseFrame++ >= releaseLength) return retire;
                return new AscentStep { Phase = AscentPhase.Pending };
            }
            var cell = Main.tile[tile.X, tile.Y];
            if (!cell.nactive() || !Main.tileSolid[cell.type] || Main.tileSolidTop[cell.type]) return retire;
            var destination = overhead.Anchor - new Vector2(0, 8);
            var distance = destination - body.Bottom;
            if (leg.supported)
                return Math.Abs(distance.Y) <= 1 && Math.Abs(distance.X) < body.width * .5f + 8
                    ? new AscentStep { Phase = AscentPhase.Rest } : retire;
            if (HasRelease &&
                Vector2.DistanceSquared(body.position, ReleasePoint(releaseFrame)) <= Deviation * Deviation)
            {
                releaseFrame++;
                return new AscentStep { Phase = AscentPhase.Lift, Axis = EdgeMove(body, body.position, body.velocity) };
            }
            if (overhead.FinishOnWings)
                return FlyOverLip(body, native, distance);
            float rise = -distance.Y;
            if (destination != leg.lastGoal || !CanFly(body, native) || leg.committed || FlightBlocked || Flying ||
                airExit.Active || rise < LiftHeight || rise > ExitRows * 16 || Math.Abs(distance.X) > ExitColumns * 16 ||
                !CompanionMovementPrediction.CanFinishLift(state.WingTime, state.JumpSpeed, rise, distance.X,
                    body.velocity.X, state.WingSlowdown, body.width)) return retire;
            var turn = body.position - new Vector2(0, rise);
            var finish = turn + new Vector2(distance.X, 0);
            if (!LiftClear(body, turn, body.position, false) || CompanionZoneMotion.Enters(body, body.position, turn) ||
                !LiftClear(body, turn, finish, true) || CompanionZoneMotion.Enters(body, turn, finish) ||
                !FootingAfterDismount(body, destination) || Hazard(body, finish)) return retire;
            return new AscentStep { Phase = AscentPhase.Lift, Axis = Math.Sign(distance.X), Jump = true };
        }
    }
}
