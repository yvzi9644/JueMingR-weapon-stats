using System;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal enum CompanionAttackOutcome { Open, Contact, LocalContact, Summoned, Obstructed, NoContact }

    internal sealed class CompanionAttackUse
    {
        internal uint Serial, Started;
        internal CompanionAttackChoice Choice;
        internal CompanionAttackOpportunity Opportunity;
        internal int Projectiles, Live;
        internal bool HandEnded, Resolved;
        internal CompanionAttackOutcome Outcome;
    }

    internal struct CompanionAttackOpportunity
    {
        internal CompanionAttackChoice Choice;
        internal Vector2 Origin, Receiver, Velocity;
        internal float Gravity, Rotation, ShotSpeed;
        internal int Shape, AmmoType, Projectile, Misses;
        internal uint Recheck;
        internal PredictionTerrain.CellLease Terrain;
        internal bool Immune;

        internal bool Same(CompanionAttackOpportunity other)
        {
            const float positionalChange = 24f;
            return Choice.SamePair(other.Choice) && AmmoType == other.AmmoType &&
                Projectile == other.Projectile && ShotSpeed == other.ShotSpeed && Gravity == other.Gravity && Shape == other.Shape &&
                Math.Abs(Rotation - other.Rotation) < .15f && !other.Immune &&
                Vector2.DistanceSquared(Origin, other.Origin) < positionalChange * positionalChange &&
                Vector2.DistanceSquared(Receiver, other.Receiver) < positionalChange * positionalChange &&
                Vector2.DistanceSquared(Velocity, other.Velocity) < 1;
        }
    }

    internal sealed partial class HostCompanions
    {
        private CompanionAttackOpportunity ObserveOpportunity(Actor actor, CompanionAttackChoice hand)
        {
            var body = actor.Body;
            var target = hand.Target;
            var ammo = hand.Weapon.useAmmo > 0 ? AttackAmmoSnapshot.Source(body, hand.Weapon) : null;
            return new CompanionAttackOpportunity
            {
                Choice = hand, Origin = body.MountedCenter, Receiver = target.Center + target.netOffset, Velocity = target.velocity,
                Gravity = body.gravDir, Rotation = body.fullRotation, Shape = (body.width << 16) | body.height,
                AmmoType = ammo?.type ?? 0, Projectile = ammo?.shoot ?? hand.Weapon.shoot,
                ShotSpeed = hand.Weapon.shootSpeed + (ammo?.shootSpeed ?? 0),
                Immune = target.dontTakeDamage || target.immune[body.whoAmI] != 0
            };
        }

        private bool AttackOpportunityExhausted(Actor actor, CompanionAttackChoice choice)
        {
            var history = actor.Combat.Misses;
            for (int i = 0; i < history.Length; i++)
            {
                ref var prior = ref history[i];
                if (prior.Misses < 3 || !prior.Choice.SamePair(choice) || !prior.Same(ObserveOpportunity(actor, choice))) continue;
                if (prior.Terrain != null && unchecked((int)(Main.GameUpdateCount - prior.Recheck)) >= 0)
                {
                    if (!prior.Terrain.Current) { prior = default; return false; }
                    prior.Recheck = Main.GameUpdateCount + 12;
                }
                return true;
            }
            return false;
        }

        private bool CurrentNativeContact(Actor actor, CompanionAttackChoice choice)
        {
            var contact = actor.Combat.LastContact;
            if (!contact.Choice.SamePair(choice) || unchecked((int)(Main.GameUpdateCount - contact.Recheck)) >= 0) return false;
            var opportunity = ObserveOpportunity(actor, choice);
            // Receive immunity caused by this hit is normal. It does not
            // erase the witnessed path for subsequent uses.
            opportunity.Immune = false;
            return contact.Same(opportunity);
        }

        private bool CanTryPreferredHand(Actor actor, CompanionAttackChoice hand)
        {
            var opportunity = ObserveOpportunity(actor, hand);
            if (opportunity.Immune) return false;
            ref var prior = ref actor.Combat.LastPreferredTrial;
            if (!prior.Same(opportunity)) return true;
            if (prior.Terrain == null || unchecked((int)(Main.GameUpdateCount - prior.Recheck)) < 0) return false;
            if (!prior.Terrain.Current) { prior = default; return true; }
            prior.Recheck = Main.GameUpdateCount + 12;
            return false;
        }

        private void ArmAttackReceipt(Actor actor, CompanionAttackChoice hand)
        {
            var body = actor.Body;
            var state = actor.Combat;
            if (!body.controlUseItem || hand.Weapon == null || !ReferenceEquals(hand.Weapon, body.HeldItem)) return;
            state.Armed = hand;
            if (!body.releaseUseItem || !FreeHand(body) || !state.PendingPreferredTrial.SamePair(hand)) return;
            var opportunity = ObserveOpportunity(actor, hand);
            HostAttackAim.ActorDirectLine(state.DirectTerrain, opportunity.Origin, opportunity.Receiver);
            opportunity.Terrain = state.DirectTerrain.FreezeCells();
            opportunity.Recheck = Main.GameUpdateCount + 12;
            state.LastPreferredTrial = opportunity;
            state.PendingPreferredTrial = default;
        }

        private CompanionAttackUse StartedAttack(Actor actor)
        {
            var state = actor.Combat;
            var hand = state.Armed;
            if (hand.Weapon == null || !hand.SameWeapon(actor.Body)) return null;
            var old = state.ActiveUse;
            if (old != null && old.Choice.SamePair(hand) && (!actor.Body.ItemAnimationJustStarted || old.Started == Main.GameUpdateCount))
                return old;
            if (actor.Body.itemAnimation <= 0 || !actor.Body.ItemAnimationJustStarted) return null;
            if (old != null) EndAttackHand(actor, old);
            // A fixed actor-local window bounds outstanding births. When a
            // very long-lived shot outlasts its slot it loses attribution,
            // without turning the missing observation into a miss.
            uint serial = ++state.UseSerial;
            if (serial == 0) serial = ++state.UseSerial;
            int index = (int)(serial % (uint)state.Uses.Length);
            var use = state.Uses[index] ?? (state.Uses[index] = new CompanionAttackUse());
            use.Serial = serial; use.Started = Main.GameUpdateCount; use.Choice = hand;
            use.Opportunity = ObserveOpportunity(actor, hand);
            use.Projectiles = use.Live = 0; use.HandEnded = use.Resolved = false; use.Outcome = CompanionAttackOutcome.Open;
            return state.ActiveUse = use;
        }

        private void ObserveAttackHand(Actor actor)
        {
            var state = actor.Combat;
            var use = StartedAttack(actor) ?? state.ActiveUse;
            if (use == null || actor.Body.itemAnimation > 0 && use.Choice.SameWeapon(actor.Body) && !actor.Body.dead) return;
            EndAttackHand(actor, use);
        }

        private void EndAttackHand(Actor actor, CompanionAttackUse use)
        {
            use.HandEnded = true;
            actor.Combat.ActiveUse = null;
            CompleteAttack(actor, use);
        }

        private void CompleteAttack(Actor actor, CompanionAttackUse use)
        {
            if (use.Resolved || !use.HandEnded || use.Live != 0) return;
            use.Resolved = true;
            if (use.Outcome != CompanionAttackOutcome.Open || actor.Body.dead || use.Opportunity.Immune) return;
            var choice = use.Choice;
            if (!choice.SameWeapon(actor.Body) || !TargetCurrent(actor, choice.Target, choice.TargetGeneration)) return;
            var opportunity = use.Opportunity;
            if (!opportunity.Same(ObserveOpportunity(actor, choice))) return;
            RecordAttackMiss(actor, opportunity, false);
            use.Outcome = CompanionAttackOutcome.NoContact;
        }

        private static void RecordAttackMiss(Actor actor, CompanionAttackOpportunity opportunity, bool blocked)
        {
            var state = actor.Combat;
            int index = 0;
            while (index < state.Misses.Length && !state.Misses[index].Choice.SamePair(opportunity.Choice)) index++;
            if (index == state.Misses.Length) index = (state.MissCursor++ & int.MaxValue) % state.Misses.Length;
            var previous = state.Misses[index];
            // Early release for a verified controlled obstruction can move
            // on at once. A few finished ordinary misses still permit spread,
            // close timing, and brief unobserved native immunity.
            opportunity.Misses = blocked ? 3 : previous.Same(opportunity) ? Math.Min(3, previous.Misses + 1) : 1;
            if (opportunity.Misses >= 3 && opportunity.Terrain == null)
            {
                // A failed trial's stopped ray is a local retry witness.
                // Check it at a staggered cadence even if the shared walking
                // cache never visits the edited shot corridor.
                HostAttackAim.ActorDirectLine(state.DirectTerrain, opportunity.Origin, opportunity.Receiver);
                opportunity.Terrain = state.DirectTerrain.FreezeCells();
            }
            opportunity.Recheck = Main.GameUpdateCount + 12;
            state.Misses[index] = opportunity;
        }

        private CompanionAttackUse ProjectileAttack(Actor actor, Projectile shot)
        {
            if (!projectiles.TryGetValue(shot.whoAmI, out var lease) || lease.Attack == 0 || lease.Key != (int)shot.key ||
                !ReferenceEquals(lease.Body, shot) || lease.Generation != actor.Generation || lease.Profile != actor.Profile.Id) return null;
            var use = actor.Combat.Uses[lease.Attack % actor.Combat.Uses.Length];
            return use?.Serial == lease.Attack ? use : null;
        }

        internal bool HasTrackedAttack(Actor actor, Projectile shot, NPC target)
        {
            var use = ProjectileAttack(actor, shot);
            return use != null && use.Choice.Target.whoAmI == target.whoAmI && use.Choice.TargetGeneration == target.generation;
        }

        internal void EndAttackProjectile(Projectile projectile)
        {
            if (!projectiles.TryGetValue(projectile.whoAmI, out var lease) || lease.Attack == 0) return;
            var actor = ProjectileActor(projectile);
            if (actor == null) return;
            var use = ProjectileAttack(actor, projectile);
            if (use == null) return;
            lease.Attack = 0;
            use.Live--;
            CompleteAttack(actor, use);
        }

        private void BlockedAttack(Actor actor, Projectile shot)
        {
            var use = ProjectileAttack(actor, shot);
            if (use == null || use.Outcome == CompanionAttackOutcome.Obstructed) return;
            var choice = use.Choice;
            if (!ReferenceEquals(choice.Target, actor.Target) || choice.TargetGeneration != actor.TargetGeneration) return;
            var obstruction = ObserveOpportunity(actor, choice);
            obstruction.Terrain = actor.AimTerrain;
            RecordAttackMiss(actor, obstruction, true);
            if (actor.Combat.LastContact.Choice.SamePair(choice)) actor.Combat.LastContact = default;
            use.Outcome = CompanionAttackOutcome.Obstructed;
        }

        internal void ObserveAttackStrike(Actor actor, Projectile shot, Item melee, NPC target, int dealt)
        {
            if (dealt <= 0) return;
            var use = shot == null ? StartedAttack(actor) ?? actor.Combat.ActiveUse : ProjectileAttack(actor, shot);
            if (use == null || shot == null && !ReferenceEquals(use.Choice.Weapon, melee)) return;
            var choice = use.Choice;
            // Multiplayer may call StrikeNPC on this connection's private
            // prediction. Packet 162 and unrelated shared damage do not
            // promote it to a server-attributed impact.
            if (target.whoAmI != choice.Target.whoAmI || target.generation != choice.TargetGeneration ||
                Main.netMode != 1 && !ReferenceEquals(target, choice.Target)) return;
            use.Outcome = Main.netMode == 1 ? CompanionAttackOutcome.LocalContact : CompanionAttackOutcome.Contact;
            actor.Combat.LastContact = use.Opportunity;
            actor.Combat.LastContact.Recheck = Main.GameUpdateCount + 90;
            var misses = actor.Combat.Misses;
            for (int i = 0; i < misses.Length; i++)
                if (misses[i].Choice.SamePair(choice)) { misses[i] = default; break; }
        }
    }
}
