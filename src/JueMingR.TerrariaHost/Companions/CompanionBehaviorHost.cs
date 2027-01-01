using System;
using JueMingR.Features.Companions;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed class CompanionBehaviorHost
    {
        internal CompanionNavigator Navigator { get; } = new CompanionNavigator();
        internal HostSwingAttack Swing { get; } = new HostSwingAttack();
        private readonly PredictionTerrain sight = new PredictionTerrain();
        private readonly int[] seenThreats = new int[Main.projectile.Length + Main.npc.Length];
        private Vector2 lastAir, anchor;
        private bool hasAir, initialized, ownerRegroup;
        private Player goalOwner;
        private int threatStamp;
        private NPC openingTarget;
        private Item openingWeapon;
        private int openingGeneration, openingSegment, openingSite = -1, rejectedSites;
        private uint nextTacticalProbe;
        private long openingZoneRevision;
        private Vector2 openingPosition, openingOrigin, enemyAtOpening;
        private PredictionTerrain.CellLease openingTerrain;
        internal CompanionOwnerTrail OwnerTrail { private get; set; }
        internal HostCompanions.TaskTravel TaskTravel { private get; set; }
        internal Guid TaskControlId { private get; set; }
        internal HostCompanions.TaskCombat TaskCombat { private get; set; }
        internal FishingThreats ConstructionThreats { private get; set; }
        internal bool? EffectiveFollow { private get; set; }

        // A task can retire between movement and the overhead HUD pass.
        internal bool MatchesMovementTask(Guid control, HostCompanions.TaskTravel travel) =>
            TaskControlId == control && ReferenceEquals(TaskTravel, travel);

        internal void ResumeStandbyAt(Player body) => anchor=body.Center;

        internal void PositionChanged(Player body)
        {
            hasAir = false;
            ownerRegroup = false;
            anchor = body.Center;
            openingTarget = null;
            openingTerrain = null;
            nextTacticalProbe = Main.GameUpdateCount;
            sight.Reset();
            Navigator.ResetPosition();
        }

        internal void RecordMovementDelivery(CompanionMovementDelivery delivery) => Navigator.RecordDelivery(delivery);
        internal void ObserveMovement(Player body, CompanionMobilityState state)
        {
            using (CompanionNativeContact.BeginReadScope()) Navigator.Observe(body, state);
        }

        private int NextThreatStamp()
        {
            if (++threatStamp == int.MaxValue) { Array.Clear(seenThreats, 0, seenThreats.Length); threatStamp = 1; }
            return threatStamp;
        }

        internal void RefreshFishingThreats(Player body, FishingThreats threats) =>
            CompanionThreatField.ObserveFishing(body, seenThreats, NextThreatStamp(), threats);

        internal CompanionMobilityFrame DecideMobility(Player body, Player owner, CompanionBehavior behavior, bool allowPlanning,
            NPC combatTarget, bool closeCombat, bool canAttack, Item pursuitWeapon, CompanionMobilityState mobility,
            bool maintainMeleeApproach = false, HostCompanions.FishingActivity fishing = null)
        {
            var currentOwner = fishing == null && (EffectiveFollow ?? (TaskTravel?.FollowOwner ?? behavior.Follow)) &&
                owner != null && owner.active && !owner.dead ? owner : null;
            bool segmentChanged = Navigator.ObserveOwnerTrail(OwnerTrail, mobility);
            if (!initialized || !ReferenceEquals(goalOwner, currentOwner))
            {
                initialized = true;
                goalOwner = currentOwner;
                anchor = body.Center;
                openingTarget = null;
                ownerRegroup = false;
                if (!segmentChanged) Navigator.IntentChanged(mobility);
            }
            if (segmentChanged || openingZoneRevision != CompanionZones.Current.Revision)
            {
                openingZoneRevision = CompanionZones.Current.Revision;
                openingTarget = null;
                openingTerrain = null;
                nextTacticalProbe = Main.GameUpdateCount;
            }
            bool inside = CompanionZoneMotion.Occupied(body, body.position);
            if (currentOwner == null && fishing == null && TaskTravel == null && !inside &&
                CompanionZoneMotion.Occupied(body, anchor - body.Size * .5f)) anchor = body.Center;
            CompanionOwnerTrail.Sample pose = default;
            bool hasPose = currentOwner != null && OwnerTrail?.TryGetCurrent(out pose) == true;
            Vector2 center = hasPose ? pose.Center : currentOwner?.Center ?? anchor;
            if (fishing != null) center = fishing.WaitingForStand ? body.Center :
                fishing.FeetGoal - new Vector2(0, body.height * .5f * body.gravDir);
            else if (TaskTravel != null && !TaskTravel.FollowOwner)
                center = TaskTravel.Feet - new Vector2(0, body.height * .5f * body.gravDir);
            Vector2 follow = center, velocity = hasPose ? pose.Velocity : currentOwner?.velocity ?? Vector2.Zero;
            // Navigation's braking envelope and TaskArrived use the same
            // acceptance. A column-specific stand can narrow the tolerance.
            float spacing = currentOwner != null ? 34f : fishing != null ? 8f : TaskTravel != null
                ? Math.Min(CompanionNavigator.TaskArrivedHorizontal,
                    TaskTravel.Destination?.StandAnchor?.TravelSpacing(body, TaskTravel.Feet) ?? body.width) : 0f;
            bool needsAir = body.wet && body.breath < body.breathMax / 3 && !body.gills && !mobility.Observed.BreathProtected;
            if (!body.wet) { lastAir = body.Center; hasAir = true; }
            bool lava = CompanionMotionProbe.InLavaDanger(body, mobility.Observed);

            var activityThreats = fishing?.Threats ?? ConstructionThreats;
            int escape;
            bool jumpClear, threat;
            if (activityThreats == null)
                threat = CompanionThreatField.Observe(body, seenThreats, NextThreatStamp(), out escape, out jumpClear);
            else
            {
                threat = activityThreats.Danger;
                escape = activityThreats.Escape;
                jumpClear = activityThreats.JumpClear;
            }
            bool emergency = needsAir || lava || threat;
            Vector2? temporary = null;
            float temporarySpacing = 0f;
            if (emergency)
            {
                if (needsAir) temporary = hasAir ? lastAir : body.Center - new Vector2(0, 80f * body.gravDir);
                else temporary = body.Center + new Vector2(escape * 56f, (lava || jumpClear ? -48f : 0f) * body.gravDir);
            }
            // A close hand may enter legal swing range before its native
            // swing connects. Keep the same bounded approach through that
            // handoff instead of turning back toward the standby anchor.
            else if (!inside && mobility.Observed.Ready && (!canAttack || maintainMeleeApproach) && combatTarget != null &&
                TryCombatPosition(body, follow, combatTarget, pursuitWeapon, closeCombat, canAttack, allowPlanning, out var opening))
            {
                temporary = opening;
                temporarySpacing = closeCombat ? 10f : 4f;
            }
            else if (canAttack || combatTarget == null) openingTarget = null;

            // Holding the current position is a request. Navigation still
            // observes an airborne body or an outstanding native operation.
            bool holdWork = ConstructionThreats != null && (TaskTravel == null || TaskTravel.LocalHold);
            bool holdBank = fishing != null && (fishing.Hold || fishing.WaitingForStand);
            bool requestHold = !inside && !temporary.HasValue && (holdWork || holdBank);

            Vector2 footOffset = new Vector2(0, body.height * .5f * body.gravDir);
            Vector2 goal = center + footOffset;
            bool followInAir = false, targetContactKnown = true;
            if (currentOwner != null)
            {
                const CompanionOwnerTrail.Contact nativeMedium = CompanionOwnerTrail.Contact.Wet |
                    CompanionOwnerTrail.Contact.Rope | CompanionOwnerTrail.Contact.Rail;
                bool mediumObserved = (pose.Mode & nativeMedium) != 0;
                targetContactKnown = hasPose && (pose.SupportKnown || mediumObserved);
                // Foot contact, not differences in armor/mount sprite sizes,
                // defines the shared target floor. History gaps alone cannot
                // prove the current owner is airborne.
                if (hasPose && body.gravDir == pose.Gravity)
                {
                    goal = CompanionOwnerTrail.FollowFeet(body, pose);
                    followInAir = CompanionOwnerTrail.FollowInAir(body, pose);
                }
            }
            var kind = currentOwner != null ? NavigationGoalKind.Follow :
                fishing != null ? NavigationGoalKind.FishingStand :
                TaskTravel != null ? NavigationGoalKind.FixedStand : NavigationGoalKind.Standby;
            // A task-owned fishing activity has already completed the trip.
            // Any later bank adjustments stay within the local fishing work.
            bool taskFishing = fishing?.OwnerTaskId != null;
            var method = taskFishing ? CompanionTravelMethod.Walk :
                TaskTravel?.Method ?? CompanionTravelMethod.Automatic;
            if (temporary.HasValue && !emergency && !canAttack)
                Navigator.ApproachOpening(temporary.Value + footOffset, temporarySpacing);
            else Navigator.OfferTemporaryControl(temporary + footOffset, temporarySpacing);
            Navigator.FixedOwnerProjectionAt = TaskTravel?.Destination?.OwnerProjectionAt;
            Navigator.HoldingPosition = TaskTravel?.LocalHold == true;
            Navigator.HoldingConstruction = requestHold && holdWork;
            var work = ConstructionThreats != null && kind == NavigationGoalKind.FixedStand ? TaskTravel : null;
            Navigator.Receiver = work?.HookFace != null ? CompanionNavigator.Landing.Hook :
                TaskTravel?.BoardForWork == true ? CompanionNavigator.Landing.Hover :
                TaskTravel?.AirWork == true ? CompanionNavigator.Landing.Transit : CompanionNavigator.Landing.Surface;
            var frame = Navigator.Decide(body, mobility, goal, velocity, new NavigationAcceptance(kind, spacing),
                emergency, escape, jumpClear, followInAir, targetContactKnown, method,
                TaskTravel?.SourcePylon, TaskTravel?.DestinationPylon, TaskControlId, taskFishing || TaskTravel != null,
                targetContactKnown ? null : pose.MissingSupportCell, requestHold, work);
            frame.TemporaryGoal = Navigator.TemporaryControl;
            return frame;
        }

        private bool TryCombatPosition(Player body, Vector2 follow, NPC target, Item weapon, bool closeCombat, bool canAttack,
            bool allowSightProbe, out Vector2 position)
        {
            float leash = TaskCombat?.Radius ?? 320f;
            position = body.Center;
            if (Vector2.DistanceSquared(position, follow) > leash * leash) return false;
            // A follower may take a nearby firing position while its owner
            // is with it. Explicit combat keeps its own leash, but an owner
            // walking out of the skirmish takes back ordinary follow even
            // while the navigator is still examining a speculative stand.
            if (goalOwner != null && TaskCombat == null)
            {
                float ownerDistance = Vector2.DistanceSquared(position, follow);
                float regroupDistance = ownerRegroup ? 52f : 96f;
                ownerRegroup = ownerDistance > regroupDistance * regroupDistance;
                if (ownerRegroup) return false;
            }
            Vector2 enemy = target.Center + target.netOffset;
            if (Vector2.DistanceSquared(enemy, position) > leash * leash || Vector2.DistanceSquared(enemy, follow) > leash * leash) return false;
            bool terrainChanged = openingTerrain != null && !openingTerrain.Current;
            if (!ReferenceEquals(openingTarget, target) || !ReferenceEquals(openingWeapon, weapon) ||
                openingGeneration != target.generation || openingSegment != (OwnerTrail?.Segment ?? 0) ||
                Vector2.DistanceSquared(enemy, enemyAtOpening) >= 24f * 24f || terrainChanged ||
                openingSite < 0 && Vector2.DistanceSquared(position, openingOrigin) >= 48f * 48f)
            {
                openingTarget = target;
                openingWeapon = weapon;
                openingGeneration = target.generation;
                openingSegment = OwnerTrail?.Segment ?? 0;
                openingOrigin = position;
                enemyAtOpening = enemy;
                openingSite = -1;
                rejectedSites = 0;
                openingTerrain = null;
            }
            if (openingSite >= 0)
            {
                var feet = openingPosition + new Vector2(0, body.height * .5f * body.gravDir);
                bool arrivedWithoutOpening = !canAttack && Vector2.DistanceSquared(position, openingPosition) <= 8f * 8f;
                if (!arrivedWithoutOpening && !CompanionZoneMotion.AtFeet(body, feet) && Vector2.DistanceSquared(openingPosition, follow) <= leash * leash &&
                    !Navigator.TemporaryStandpointFailed(feet))
                {
                    position = openingPosition;
                    return true;
                }
                rejectedSites |= 1 << openingSite;
                openingSite = -1;
            }
            if (!allowSightProbe || unchecked((int)(Main.GameUpdateCount - nextTacticalProbe)) < 0) return false;
            nextTacticalProbe = Main.GameUpdateCount + 6;
            int toward = Math.Sign(enemy.X - openingOrigin.X);
            if (toward == 0) toward = body.direction;
            var geometry = new CompanionShotGeometry(body, weapon);
            for (int candidate = 0; candidate < 3; candidate++)
            {
                if ((rejectedSites & (1 << candidate)) != 0) continue;
                int side = candidate == 1 ? -toward : toward;
                var destination = closeCombat ? enemy - new Vector2(side * (target.width * .5f + body.width * .5f),
                    (body.height - target.height) * .5f * body.gravDir) + new Vector2(0, candidate == 2 ? -24 * body.gravDir : 0) :
                    openingOrigin + (candidate == 2 ? new Vector2(toward * 64, -52 * body.gravDir) : new Vector2(side * 96, 0));
                if (Vector2.DistanceSquared(destination, follow) > leash * leash ||
                    CompanionZoneMotion.Occupied(body, destination - body.Size * .5f) ||
                    !LocalOpening(body, target, weapon, geometry, destination, enemy)) continue;
                position = openingPosition = destination;
                openingSite = candidate;
                openingTerrain = sight.FreezeCells();
                return true;
            }
            return false;
        }

        private bool LocalOpening(Player body, NPC target, Item weapon, CompanionShotGeometry geometry, Vector2 destination, Vector2 enemy)
        {
            sight.Reset();
            if (weapon != null && CompanionItemRules.ContactSwing(weapon))
                return Swing.ActorOpening(body, weapon, target, body.position + destination - body.Center, sight) == HostAttackReachability.Reachable;
            if (!geometry.KnownFamily) return HostAttackAim.ActorDirectLine(sight, destination, enemy);
            return geometry.Opening(body, target, sight, destination - body.Center, out _) == HostAttackReachability.Reachable;
        }
    }
}
