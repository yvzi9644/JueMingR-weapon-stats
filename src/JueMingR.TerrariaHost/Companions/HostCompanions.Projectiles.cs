using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private sealed class ProjectileLease
        {internal Projectile Body;internal int Key;internal Guid Profile;internal long Generation;internal bool Attached;internal uint Attack;}
        // Indexed by the native pool slot, with its actual key and activation.
        // Reusing a pool or player slot can never inherit this control lease.
        private readonly Dictionary<int,ProjectileLease> projectiles=new Dictionary<int,ProjectileLease>();

        private sealed class FishingEchoLease
        {
            internal CompanionConnection Sender;
            internal SourceFlow SenderFlow;
            internal long Activation, StopBarrier, SubmittedActivation;
            internal Player SubmittedBody;
            internal Dictionary<SourceFlow, (CompanionConnection Connection, long Marker)> Prefixes;
        }

        // Unlike the pool-slot lease, a float's exact wire key survives Kill
        // and same-index reuse. The table cannot add a second entry for an
        // indistinguishable wrapped key. No elapsed-time eviction is safe.
        private readonly Dictionary<int, FishingEchoLease> fishingEchoes = new Dictionary<int, FishingEchoLease>();
        // ClearWorldSources is the shared-world/primary receive boundary.
        // Selecting another character can advance the avatar session while
        // the same primary stream still has an old body's packets queued.

        private void OwnFishingEcho(Actor actor, Projectile shot)
        {
            if (Main.netMode != 1 || actor.Connection == null) return;
            int key = (int)shot.key;
            // Native wrap can produce the same wire value. Keep filtering
            // that exact ambiguous value; never apply the old drain to it.
            fishingEchoes[key] = new FishingEchoLease { Sender = actor.Connection, SenderFlow = actor.WorldSource, Activation = actor.Generation };
        }

        // A server allocation is an explicit native instruction to assign a
        // fresh receiver-owned key, not an ordinary relay of the given key.
        private static bool ServerAllocatesProjectile(byte[] packet, int start, int length) =>
            packet[start] == 27 && length >= 25 && (packet[start + 23] & 4) != 0 && (packet[start + 24] & 4) != 0;

        private bool IsLocalProjectileEcho(ProjectileKey key)
        {
            return fishingEchoes.ContainsKey((int)key) || key.TryGetActive(out var projectile) && ProjectileActor(projectile) != null;
        }

        // Each supported vanilla rod issues one native birth per ItemCheck.
        // One native pool of outstanding complete keys bounds recovery state;
        // never drop an unproved key to make another launch appear safe.
        private bool FishingEchoRoom(Actor actor) => Main.netMode != 1 || actor.Connection == null ||
            fishingEchoes.Count < Main.maxProjectiles;

        private void RecordFishingEchoStop(Actor actor, int key)
        {
            if (!fishingEchoes.TryGetValue(key, out var lease) || lease.Activation != actor.Generation ||
                !ReferenceEquals(lease.Sender, actor.Connection) || !ReferenceEquals(lease.SenderFlow, actor.WorldSource)) return;
            lease.Prefixes = null;
            lease.StopBarrier = RequestSourcePrefix(actor.WorldSource);
            // A successful 29 freezes this body's outgoing order. Death can
            // renew the activation before 154, but never this wire identity.
            lease.SubmittedActivation=actor.Generation;
            lease.SubmittedBody=actor.Body;
        }

        private void RetireFishingEchoReceiver(Actor actor, CompanionConnection endpoint)
        {
            // Closing this receiver prevents further GetData on its old
            // queue. It is not proof that other streams drained its sends.
            foreach (var lease in fishingEchoes.Values)
            {
                if (ReferenceEquals(lease.Sender, endpoint))
                {
                    lease.Sender = null;
                    lease.SenderFlow = null;
                    lease.SubmittedBody=null;
                }
                if (lease.Prefixes != null && lease.Prefixes.TryGetValue(actor.WorldSource, out var prefix) &&
                    ReferenceEquals(prefix.Connection, endpoint)) lease.Prefixes.Remove(actor.WorldSource);
            }
            AdvanceFishingEchoes(null, 0);
        }

        private void AdvanceFishingEchoes(Actor source, long marker)
        {
            if (fishingEchoes.Count == 0) return;
            List<int> complete = null;
            foreach (var pair in fishingEchoes)
            {
                var lease = pair.Value;
                if (lease.Prefixes == null && source != null && ReferenceEquals(lease.Sender, source.Connection) &&
                    ReferenceEquals(lease.SenderFlow, source.WorldSource) && ReferenceEquals(lease.SubmittedBody,source.Body) &&
                    lease.Activation==lease.SubmittedActivation &&
                    lease.StopBarrier != 0 && marker >= lease.StopBarrier)
                {
                    // The originating FIFO has actually consumed 29. Only
                    // now can another stream's ping certify its queued prefix.
                    lease.Prefixes = new Dictionary<SourceFlow, (CompanionConnection, long)>
                        { [primarySource] = (null, RequestSourcePrefix(primarySource)) };
                    foreach (var receiver in actors.Values)
                    {
                        var connection = receiver.Connection;
                        if (connection == null || connection.FinishedAndDrained || receiver.Closing || receiver == source) continue;
                        lease.Prefixes[receiver.WorldSource] = (connection, RequestSourcePrefix(receiver.WorldSource));
                    }
                }
                if (lease.Prefixes == null) continue;
                bool drained = true;
                foreach (var entry in lease.Prefixes)
                    if (entry.Key.Completed < entry.Value.Marker && entry.Value.Connection?.FinishedAndDrained != true)
                    { drained = false; break; }
                if (drained) (complete ?? (complete = new List<int>())).Add(pair.Key);
            }
            if (complete != null) foreach (int key in complete) fishingEchoes.Remove(key);
        }
        internal void ProjectileBorn(Player player,Projectile projectile)
        {
            var a=Owned(player);if(a==null || !a.Ready || a.Closing || player.dead || projectile.owner!=player.whoAmI || projectile.key.Spawner!=player.whoAmI)return;
            bool hook=projectile.aiStyle==7;
            bool attached=projectile.bobber || player.HeldItem.channel || projectile.minion || projectile.sentry || Main.projPet[projectile.type] || projectile.ownerHitCheck || hook || projectile.aiStyle==3 || projectile.aiStyle==15 || projectile.aiStyle==19 || projectile.aiStyle==20;
            var lease = new ProjectileLease{Body=projectile,Key=(int)projectile.key,Profile=a.Profile.Id,Generation=a.Generation,Attached=attached};
            // The native pool may recycle a projectile without a Kill effect.
            // An outstanding use with an unobserved end simply loses this
            // slot's attribution when the pool is reused.
            projectiles[projectile.whoAmI]=lease;
            if(hook)a.Mobility.SetHook(projectile);
            if(projectile.bobber)CompanionBobberBorn(a,projectile);
            if(player.HeldItem.channel && projectile.type==player.HeldItem.shoot)a.Combat.ControlledShot=projectile;
        }
        internal void AttackProjectileBorn(Actor actor, Projectile shot, Item source)
        {
            if (!ReferenceEquals(ProjectileActor(shot), actor) || !ReferenceEquals(actor.Combat.Armed.Weapon, source)) return;
            var use = StartedAttack(actor);
            if (use == null) return;
            if (DoesStaySummoned(source))
            {
                if (!shot.minion && !shot.sentry) return;
                use.Outcome = CompanionAttackOutcome.Summoned;
                actor.Combat.NextSummon = Main.GameUpdateCount + 90;
                return;
            }
            projectiles[shot.whoAmI].Attack = use.Serial;
            use.Projectiles++;
            use.Live++;
        }
        internal void AttackProjectileChild(Actor actor, Projectile parent, Projectile child)
        {
            var use = ProjectileAttack(actor, parent);
            if (use == null || !ReferenceEquals(ProjectileActor(child), actor)) return;
            projectiles[child.whoAmI].Attack = use.Serial;
            use.Projectiles++;
            use.Live++;
        }
        internal Actor ProjectileActor(Projectile p)
        {
            ProjectileLease lease;Actor a;
            return projectiles.TryGetValue(p.whoAmI,out lease) && ReferenceEquals(lease.Body,p) && lease.Key==(int)p.key && actors.TryGetValue(lease.Profile,out a) && a.Generation==lease.Generation && ReferenceEquals(Owned(a.Body),a)?a:null;
        }
        private void RetireProjectiles(Actor a)
        {
            RetireMobilityHand(a);
            // Native Kill may create another native projectile. Retirement is
            // a low-frequency boundary; snapshot leases before that callback.
            foreach(var lease in new List<ProjectileLease>(projectiles.Values))
            {
                var p=lease.Body;if(lease.Profile!=a.Profile.Id || lease.Generation!=a.Generation || !p.active || lease.Key!=(int)p.key || !lease.Attached)continue;
                // End owner-following/channel/minion controllers while their
                // original body still exists. Ordinary released arrows remain
                // in flight and never acquire a successor activation's scope.
                using(CompanionHooks.Enter(a,a.Aim))p.Kill();
            }
        }
    }
}
