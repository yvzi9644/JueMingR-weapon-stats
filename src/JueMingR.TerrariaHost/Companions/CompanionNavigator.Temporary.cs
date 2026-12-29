using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class CompanionNavigator
    {
        // A proposal belongs to this Decide only. Keep the long goal, route
        // and task receipts intact while borrowing the local step selector.
        private Vector2? offeredGoal, tacticalGoal;
        private float offeredSpacing, tacticalSpacing, tacticalBest;
        private int tacticalStall;
        private bool resumeNavigation, needsOpening, canHoldTactical;
        private NavigationAcceptance TacticalAcceptance =>
            new NavigationAcceptance(NavigationGoalKind.Tactical, tacticalSpacing);

        internal void OfferTemporaryControl(Vector2? feet, float spacing)
        {
            offeredGoal = feet;
            offeredSpacing = spacing;
            needsOpening = false;
        }

        // An unproven opening may be close enough to brake yet still outside
        // the host's tighter test for immediate rejection. Don't let neutral
        // inputs renew that unsuccessful approach indefinitely.
        internal void ApproachOpening(Vector2 feet, float spacing)
        {
            OfferTemporaryControl(feet, spacing);
            needsOpening = true;
        }

        // The behavior host owns the candidate list. Report only this site's
        // real lack of progress; no long-route block or task failure follows.
        internal bool TemporaryStandpointFailed(Vector2 feet) =>
            tacticalGoal == feet && tacticalStall >= 60 && !committed;

        private void ObserveTactical(Player body)
        {
            var feet = CompanionNativeContact.Feet(body);
            float distance = Vector2.Distance(feet, tacticalGoal.Value);
            // A neutral delivery can be holding a usable melee position.
            // Apply the same grounded arrival test as Decide. The behavior
            // host still rejects an arrived site without an attack opening.
            bool holding = canHoldTactical && TacticalAcceptance.ObservesArrival(feet, tacticalGoal.Value, body.velocity, supported);
            if (supported && (holding || distance <= tacticalBest - 4f))
            {
                tacticalBest = distance;
                tacticalStall = 0;
            }
            else if (tacticalStall < 60) tacticalStall++;
        }

        private void Interrupt()
        {
            TemporaryControl = resumeNavigation = true;
            tacticalGoal = null;
            ClearProgram();
        }

        private bool SelectTactical(Vector2 feet, Vector2? offered, float spacing, out NavigationAcceptance desired)
        {
            desired = default;
            // Neither starting nor withdrawing a firing position can cut a
            // jump in half. Its real landing determines who can take over.
            if (!committed && (tacticalGoal != offered || offered.HasValue && tacticalSpacing != spacing))
            {
                tacticalGoal = offered;
                tacticalSpacing = spacing;
                tacticalStall = 0;
                if (offered.HasValue) tacticalBest = Vector2.Distance(feet, offered.Value);
                ClearProgram();
            }
            if (!tacticalGoal.HasValue) return false;
            // The offered site can change during a previous site's committed
            // jump. Credit readiness only to the site actually being executed.
            canHoldTactical = offered == tacticalGoal && !needsOpening;
            TemporaryControl = resumeNavigation = true;
            desired = TacticalAcceptance;
            return true;
        }

        private void ResumeNavigation(Vector2 feet)
        {
            if (!resumeNavigation) return;
            resumeNavigation = false;
            // Rebase at the real post-interruption pose. Movement made for a
            // rescue or a shot cannot advance the task nor retire a route edge.
            progressFeet = feet;
            hasProgressFeet = true;
            if (route != null)
                routeBestRemaining = route.Observe(feet, out float off) + off;
        }
    }
}
