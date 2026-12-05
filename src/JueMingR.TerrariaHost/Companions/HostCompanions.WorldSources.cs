using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class SourceFlow
        {
            internal long Sent,Completed;internal bool Requested,Outstanding,Snapshot;
            internal readonly HashSet<int> SeenNpc=new HashSet<int>();
            internal readonly Queue<long> Pings=new Queue<long>();
        }
        private sealed class WorldLease
        {
            internal Actor Source,Pending;internal bool Waiting,AwaitBaseline,Terminated,NpcBaseline;internal long Barrier;
            internal bool InterestRetired,InterestInside,InactiveBaseline,RequiredBaseline;
            internal bool FilteredCandidate;internal Vector2 FilteredPoint;
            internal int Key;
            internal NpcHousing Housing;
            internal NpcHousing PrimaryHousing;

        }
        private readonly SourceFlow primarySource=new SourceFlow();

        private bool issuingPrimaryBarrier;
        private readonly Dictionary<int,WorldLease> npcSources=new Dictionary<int,WorldLease>();
        private const int TerrainAttemptLimit = 3;
        private const uint TerrainInterestTicks = 180, TerrainBackoffTicks = 120;
        private static readonly object terrainEnvironment = new object(), terrainNavigation = new object(), terrainObservation = new object();

        private sealed class TerrainClaim
        {
            internal readonly Actor Actor;
            internal readonly long Generation;
            internal readonly CompanionConnection Connection;
            internal readonly object Owner;
            internal uint LastSeen, LastReceiptDue;
            internal int Attempts;

            internal TerrainClaim(Actor actor, object owner, uint now)
            {
                Actor = actor;
                Generation = actor.Generation;
                Connection = actor.Connection;
                Owner = owner;
                LastSeen = now;
            }

            internal bool Matches(Actor actor, object owner) => ReferenceEquals(Actor, actor) && ReferenceEquals(Owner, owner) &&
                Generation == actor.Generation && ReferenceEquals(Connection, actor.Connection);

            internal bool Fresh(uint now) => now - LastSeen <= TerrainInterestTicks;

            internal bool Current(uint now) => Matches(Actor, Owner) && TerrainActorCurrent(Actor) && TerrainOwnerCurrent(Actor, Owner) &&
                (Fresh(now) || Attempts != 0 && (Owner is TaskExecution || Owner is TaskTravel || Owner is FishingActivity));
        }

        // One physical lane per native section, regardless of how many real
        // operations need it. A claim only counts requests made during its own
        // demand; a later claim cannot inherit or extend another claim's wait.
        private sealed class TerrainDemand
        {
            internal Point Cell;
            internal uint? NextAttempt;
            internal readonly List<TerrainClaim> Claims = new List<TerrainClaim>();
        }

        private readonly Dictionary<int, TerrainDemand> terrainRequested = new Dictionary<int, TerrainDemand>();
        private readonly Queue<int> terrainTurn = new Queue<int>();
        private readonly Dictionary<int,WorldLease> projectileSources=new Dictionary<int,WorldLease>();
        private SourceFlow Flow(Actor a){return a==null?primarySource:a.WorldSource;}
        private static long RequestSourcePrefix(SourceFlow flow)
        {
            flow.Requested = true;
            return flow.Sent + 1;
        }
        private void RetireObserver(Actor actor)
        {
            RetireSiteQueries(actor);
            foreach (var demand in terrainRequested.Values)
                demand.Claims.RemoveAll(claim => ReferenceEquals(claim.Actor, actor));
            if(!HasActors)
            {
                ClearNpcHitState();
                // No released role remains retained by an idle world lease.
                // Keep only ping markers already on the primary wire so their
                // replies can drain without becoming vanilla user pings.
                npcSources.Clear();projectileSources.Clear();
                observedNpcs=null;npcStates=null;npcDependencies.Clear();observedWallHead=-1;observationStep=UInt32.MaxValue;
                primarySource.Snapshot=primarySource.Requested=false;primarySource.SeenNpc.Clear();return;
            }
            foreach(var lease in npcSources.Values)RetireLease(lease,actor);
            foreach(var lease in projectileSources.Values)RetireLease(lease,actor);
            // Identity evidence must not retain a retired role/body through
            // otherwise inactive NPC metadata after its save has released it.
            if(npcStates!=null)foreach(var state in npcStates)if(state!=null)
            {if(ReferenceEquals(state.Source,actor)){state.Source=null;state.PhaseReady=state.PhysicsKnown=state.BattleReady=false;}if(ReferenceEquals(state.SnapshotSource,actor)){state.SnapshotSource=null;state.SnapshotComplete=false;state.Snapshot=0;}}
        }
        private void RetireLease(WorldLease lease,Actor actor)
        {
            if(ReferenceEquals(lease.Housing.Source,actor)){lease.Housing.HasSource=false;lease.Housing.Source=null;}
            if(!ReferenceEquals(lease.Source,actor) && (!lease.Waiting || !ReferenceEquals(lease.Pending,actor)))return;
            lease.Source=lease.Pending=null;lease.Waiting=lease.AwaitBaseline=true;
            lease.Barrier=primarySource.Sent+1;primarySource.Requested=true;
        }
        private void RequestSharedTerrain()
        {
            if(Main.netMode!=1 || Main.sectionManager==null)return;
            foreach (var actor in actors.Values)
            {
                if (actor.Closing || actor.Connection == null || !actor.Ready && !actor.ReservedBodySpawned || actor.Body.dead) continue;
                var center = actor.Body.Center.ToTileCoordinates();
                RegisterSharedTerrainDependency(actor, center, false);
                RegisterEnvironmentTerrain(actor, center);
            }
            // Only the primary decoder resolves a section. Rotate past
            // cooling/idle lanes, and still send at most one per outer update.
            uint now = Main.GameUpdateCount;
            for (int remaining = terrainTurn.Count; remaining > 0; remaining--)
            {
                int key = terrainTurn.Dequeue();
                var demand = terrainRequested[key];
                if (Main.sectionManager.SectionLoaded(key / 65536, key % 65536))
                {
                    terrainRequested.Remove(key);
                    continue;
                }
                bool slotOpen = !demand.NextAttempt.HasValue || TerrainTimeReached(now, demand.NextAttempt.Value);
                Actor requester = null;
                int backoff = 0;
                for (int i = demand.Claims.Count - 1; i >= 0; i--)
                {
                    var claim = demand.Claims[i];
                    if (!claim.Current(now)) { demand.Claims.RemoveAt(i); continue; }
                    // Suspended work retains its own history but does not
                    // spend attempts while nobody is reading this dependency.
                    if (!slotOpen || !claim.Fresh(now) || claim.Attempts >= TerrainAttemptLimit) continue;
                    requester = claim.Actor;
                    backoff = Math.Max(backoff, claim.Attempts + 1);
                }
                if (demand.Claims.Count == 0 && slotOpen)
                {
                    terrainRequested.Remove(key);
                    continue;
                }
                terrainTurn.Enqueue(key);
                if (requester == null) continue;

                TryRequestTerrain(demand.Cell, requester.Body.team);
                // A replacement may join an exhausted lane, but it cannot
                // shorten the delay already owed by the last physical send.
                demand.NextAttempt = now + TerrainBackoffTicks * (uint)backoff;
                foreach (var claim in demand.Claims)
                {
                    if (!claim.Fresh(now) || claim.Attempts >= TerrainAttemptLimit) continue;
                    if (++claim.Attempts == TerrainAttemptLimit) claim.LastReceiptDue = demand.NextAttempt.Value;
                }
                break;
            }
        }

        private static int TerrainKey(int sectionX, int sectionY) => sectionX * 65536 + sectionY;
        private static bool TerrainTimeReached(uint now, uint due) => unchecked((int)(now - due)) >= 0;
        private static bool TerrainActorCurrent(Actor actor) => !actor.Closing && !actor.Faulted && !actor.Body.dead && actor.Connection != null;

        private static object TerrainWorkOwner(Actor actor)
        {
            if (actor.TaskWork is TaskJob job) return job.Paused ? null : (object)job.Current ?? terrainObservation;
            if (actor.ContinuousSiteFishing is TaskExecution fishing && actor.TaskControlId == fishing.Job.Id)
                return fishing.Job.Paused ? null : fishing;
            return terrainObservation;
        }

        private static object TerrainFishingOwner(Actor actor, FishingActivity activity) =>
            activity.OwnerTaskId is Guid task
                ? actor.TaskControlId == task ? (object)CurrentFishingExecution(actor) ?? activity : null
                : activity;

        private static bool TerrainOwnerCurrent(Actor actor, object owner)
        {
            if (owner is TaskExecution) return ReferenceEquals(TerrainWorkOwner(actor), owner);
            if (owner is TaskTravel travel) return ReferenceEquals(actor.TaskTravel, travel) && actor.TaskControlId == travel.Control &&
                (actor.TaskWork ?? actor.ContinuousSiteFishing?.Job)?.Paused != true;
            if (owner is FishingActivity activity) return ReferenceEquals(actor.Fishing, activity) &&
                (!activity.OwnerTaskId.HasValue || activity.OwnerTaskId == actor.TaskControlId &&
                    (actor.TaskWork ?? actor.ContinuousSiteFishing?.Job)?.Paused != true);
            return owner != null;
        }

        private bool TerrainDependencyExhausted(Actor actor, Point point) =>
            TerrainClaimExhausted(actor, point, TerrainWorkOwner(actor));

        private bool TerrainClaimExhausted(Actor actor, Point point, object owner)
        {
            if (Main.netMode != 1 || Main.sectionManager == null || !TerrainActorCurrent(actor) || !TerrainOwnerCurrent(actor, owner) ||
                !terrainRequested.TryGetValue(TerrainKey(Netplay.GetSectionX(point.X), Netplay.GetSectionY(point.Y)), out var demand) ||
                WorldTileKnowledge.CellKnown(point.X, point.Y)) return false;
            uint now = Main.GameUpdateCount;
            foreach (var claim in demand.Claims)
                if (claim.Matches(actor, owner)) return claim.Attempts >= TerrainAttemptLimit && claim.Current(now) &&
                    TerrainTimeReached(now, claim.LastReceiptDue);
            return false;
        }

        private void RegisterSharedTerrainDependency(Actor actor, Point point) =>
            RegisterSharedTerrainDependency(actor, point, true);

        private void RegisterSharedTerrainDependency(Actor actor, Point point, bool owned) =>
            RegisterTerrainClaim(actor, point, owned ? TerrainWorkOwner(actor) : terrainEnvironment);

        private void RegisterNavigationTerrain(Actor actor, Point point, TaskTravel travel = null) =>
            RegisterTerrainClaim(actor, point, (object)travel ?? terrainNavigation);

        private void RegisterFishingTerrain(Actor actor, Point point, FishingActivity activity) =>
            RegisterTerrainClaim(actor, point, TerrainFishingOwner(actor, activity));

        private bool FishingTerrainExhausted(Actor actor, Point point, FishingActivity activity) =>
            TerrainClaimExhausted(actor, point, TerrainFishingOwner(actor, activity));

        private void RegisterTerrainClaim(Actor actor, Point point, object owner)
        {
            if (Main.netMode != 1 || Main.sectionManager == null || !TerrainActorCurrent(actor) || !TerrainOwnerCurrent(actor, owner) ||
                !WorldGen.InWorld(point.X, point.Y, 0) || WorldTileKnowledge.CellKnown(point.X, point.Y)) return;
            int x = Netplay.GetSectionX(point.X), y = Netplay.GetSectionY(point.Y);
            int key = TerrainKey(x, y);
            if (!terrainRequested.TryGetValue(key, out var demand))
            {
                demand = new TerrainDemand
                {
                    Cell = new Point(Math.Max(10, Math.Min(Main.maxTilesX - 11, x * Main.sectionWidth + Main.sectionWidth / 2)),
                        Math.Max(10, Math.Min(Main.maxTilesY - 11, y * Main.sectionHeight + Main.sectionHeight / 2)))
                };
                terrainRequested.Add(key, demand);
                terrainTurn.Enqueue(key);
            }
            uint now = Main.GameUpdateCount;
            foreach (var claim in demand.Claims)
            {
                if (!claim.Matches(actor, owner)) continue;
                claim.LastSeen = now;
                return;
            }
            demand.Claims.Add(new TerrainClaim(actor, owner, now));
        }

        private static void TryRequestTerrain(Point point, int team) => NetMessage.SendData(8, -1, -1, null, point.X, point.Y, team);
        private bool SourceAlive(Actor a){return a==null?owner!=null:a.Ready && !a.Closing && a.Connection!=null;}
        private bool Route(WorldLease lease,Actor received,Vector2 point,bool baseline=false)
        {
            bool restart=false;
            if(lease.Waiting)
            {
                // A recalled stream cannot answer its outstanding barrier.
                // Retire only this object's pending choice and select afresh.
                if(!SourceAlive(lease.Pending)){lease.Waiting=false;lease.AwaitBaseline=true;restart=true;}
                else if(Flow(lease.Pending).Completed<lease.Barrier)return false;
                else {lease.Source=lease.Pending;lease.Waiting=false;lease.AwaitBaseline=true;}
            }
            Actor desired=Observer(point);
            bool sourceAlive=SourceAlive(lease.Source);
            var oldPosition=lease.Source==null?owner?.Center??point:lease.Source.Body.Center;
            var desiredPosition=desired==null?owner?.Center??point:desired.Body.Center;
            if(restart || !ReferenceEquals(desired,lease.Source) && (!sourceAlive || Vector2.DistanceSquared(oldPosition,point)>Vector2.DistanceSquared(desiredPosition,point)+256*256))
            {
                // Freeze only this object's old source BEFORE sending the new
                // source's ping. Its later reply is causally after every old
                // state already applied here; wall-clock arrival is not a stamp.
                var flow=Flow(desired);lease.Pending=desired;lease.Waiting=true;lease.Barrier=flow.Sent+1;flow.Requested=true;return false;
            }
            if(!ReferenceEquals(lease.Source,received))return false;
            if(baseline)lease.AwaitBaseline=false;
            return !lease.AwaitBaseline;
        }
        private bool RouteNpc(Actor source,byte[] data,int start,int length)
        {
            if(length<3)return false;int slot=data[start+1];WorldLease lease;
            if(data[start]==23 && Flow(source).Snapshot)Flow(source).SeenNpc.Add(slot);
            if(!npcSources.TryGetValue(slot,out lease)){lease=new WorldLease{Source=source,AwaitBaseline=true};npcSources.Add(slot,lease);}
            if(RequiredNpcPacket(data,start,length) && Flow(source).Snapshot)
            {lease.Source=source;lease.Pending=null;lease.Waiting=false;lease.RequiredBaseline=lease.AwaitBaseline=true;return true;}
            if(data[start]==23 && !lease.NpcBaseline && !lease.InterestRetired && !lease.InactiveBaseline && !lease.RequiredBaseline)
            {
                // A routed primary packet can have been filtered before any
                // ready actor needed it. That source record owns no consumed
                // baseline yet; the first usable initial frame can seed it.
                // An actually decoded inactive/dead NPC is still a baseline.
                lease.Source=source;lease.Pending=null;lease.Waiting=false;lease.AwaitBaseline=true;return true;
            }
            // A requested coherent root baseline has already crossed its source
            // barrier. Consume that enumeration before ordinary distance-based
            // handoff can choose another stream for one of its linked slots.
            if(data[start]==23 && lease.RequiredBaseline && !lease.Waiting && ReferenceEquals(lease.Source,source) && Flow(source).Snapshot)return true;
            var npc=observedNpcs==null?Main.npc[slot]:observedNpcs[slot];
            var point=data[start]==23 && length>=19?new Vector2(BitConverter.ToSingle(data,start+3),BitConverter.ToSingle(data,start+7)):npc.Center;
            bool accepted=Route(lease,source,point,data[start]==23);
            if(accepted && data[start]==23)lease.AwaitBaseline=true;
            return accepted && (data[start]==23 || npc.generation==data[start+2]);
        }
        private void CheckNpcInterestReentry(NPC npc)
        {
            WorldLease lease;if(!npcSources.TryGetValue(npc.whoAmI,out lease) || !lease.InterestRetired && !lease.FilteredCandidate)return;
            // A real23 filtered before its first decode has no NPC body,
            // revision or consumed baseline. Its bounded slot candidate still
            // records a real region worth enumerating when a live role enters.
            // This is separate from terrain loading and from old-body reentry.
            var point=lease.FilteredCandidate?lease.FilteredPoint:npc.Center;
            bool inside=NeededNpc(point);
            if(!inside){lease.InterestInside=false;return;}
            if(lease.InterestInside)return;
            lease.InterestInside=true;
            // Interest is not terrain knowledge. Reuse the source's single
            // in-flight barrier/snapshot lane even for the SAME live actor and
            // an already loaded section. Coalesce entries behind its next ping;
            // an older snapshot/49 cannot complete this newer restoration.
            var desired=Observer(point);var flow=Flow(desired);
            lease.Pending=desired;lease.Waiting=lease.AwaitBaseline=true;
            lease.Barrier=flow.Sent+1;flow.Requested=true;
        }
        private bool RouteProjectile(Actor source,byte[] data,int start,int length)
        {
            if(length<13)return false;var key=(ProjectileKey)BitConverter.ToInt32(data,start+1);int slot=key.Spawner*1024+key.Index;WorldLease lease;
            var point=new Vector2(BitConverter.ToSingle(data,start+5),BitConverter.ToSingle(data,start+9));
            // Native 29 is broadcast globally. The primary stream is the sole
            // terminal consumer, even while an AI source barrier is pending.
            // Retain its exact key so a late 27 cannot resurrect that identity.
            if(data[start]==29)
            {
                if(source!=null)return false;
                if(projectileSources.TryGetValue(slot,out lease))
                {int age=(key.Generation-((ProjectileKey)lease.Key).Generation)&16383;if(lease.Key!=(int)key && (age==0 || age>=8192))return false;}
                else {lease=new WorldLease();projectileSources.Add(slot,lease);}
                lease.Key=(int)key;lease.Terminated=true;return true;
            }
            if(!projectileSources.TryGetValue(slot,out lease))
            {
                Projectile old;bool known=key.TryGet(out old);
                lease=new WorldLease{Source=source,Key=(int)key};projectileSources.Add(slot,lease);
                if(data[start]==27 && !known)return true;
                lease.Source=null;
            }
            if(data[start]==27 && lease.Key!=(int)key)
            {
                var previous=(ProjectileKey)lease.Key;
                // Native generation is a 14-bit serial number. A late packet
                // from an older stream cannot resurrect the retired generation.
                int distance=(key.Generation-previous.Generation)&16383;
                if(distance==0 || distance>=8192 || !SourceAlive(source))return false;
                // The sender reused this native pool index, so its preceding
                // generation is retired. End a still-visible old replica
                // before NewProjectileSetup replaces the key lookup; a later
                // primary 29 can no longer look up that old object afterward.
                Projectile retired;if(previous.TryGetActive(out retired))retired.Kill();
                // This is a full birth of a DIFFERENT native identity, not a
                // delta handoff for the old object. Ordinary projectiles may
                // send this 27 only once, so admit it now from its live source;
                // never discard it behind the old generation's ping barrier.
                lease.Key=(int)key;lease.Source=source;lease.Pending=null;lease.Waiting=lease.AwaitBaseline=lease.Terminated=false;return true;
            }
            if(lease.Key!=(int)key)return false;
            if(lease.Terminated)return false;
            // A legal primary 27 is the human native consumer's update, not
            // an optional AI observation. Admit it now and retire an old source
            // wait. Later area changes may still transfer this same key through
            // Route's existing ordered barrier; primary history is not a lock.
            if(source==null){lease.Source=lease.Pending=null;lease.Waiting=lease.AwaitBaseline=false;return true;}
            return Route(lease,source,point,true);
        }
        internal void PrimaryPingSent(){primarySource.Pings.Enqueue(sendingPlayerSlotFence!=0?-sendingPlayerSlotFence:issuingPrimaryBarrier?primarySource.Sent:0);}
        internal bool PrimaryPingReceived()
        {
            if(primarySource.Pings.Count==0)return false;long marker=primarySource.Pings.Dequeue();if(marker==0)return false;
            if(marker<0){CompletePrimarySlotFence(-marker);return true;}
            CompleteSource(null,marker);return true;
        }
        private void ActorPingReceived(Actor a)
        {
            if (a.WorldSource.Pings.Count == 0) return;
            long marker = a.WorldSource.Pings.Dequeue();
            if (marker < 0) WormholeFenceReceived(a, marker);
            else if (marker > 0) CompleteSource(a, marker);
        }
        private void CompleteSource(Actor source,long marker)
        {
            var flow=Flow(source);flow.Completed=marker;flow.Outstanding=false;
            AdvanceFishingEchoes(source, marker);
            bool refresh=false;
            foreach(var lease in npcSources.Values)if(lease.Waiting && ReferenceEquals(lease.Pending,source) && lease.Barrier<=marker)
            {lease.Source=source;lease.Waiting=false;lease.AwaitBaseline=true;refresh=true;}
            foreach(var lease in projectileSources.Values)if(lease.Waiting && ReferenceEquals(lease.Pending,source) && lease.Barrier<=marker)
            {lease.Source=source;lease.Waiting=false;lease.AwaitBaseline=true;}
            if(!refresh)return;
            // 154 establishes order only. Native 8 enumerates fresh active NPC
            // snapshots even when terrain sections were already sent; 49 ends
            // that enumeration. Missing slots then represent inactive bodies.
            flow.Snapshot=true;flow.SeenNpc.Clear();var p=source==null?owner:source.Body;
            int x=(int)(p.Center.X/16),y=(int)(p.Center.Y/16);
            if(source==null)NetMessage.SendData(8,-1,-1,null,x,y,p.team);
            else source.Connection.Send(CompanionConnection.Packet(8,w=>{w.Write(x);w.Write(y);w.Write((byte)p.team);}));
        }
        internal void CompleteNpcSnapshot(Actor source)
        {
            var flow=Flow(source);if(!flow.Snapshot)return;flow.Snapshot=false;
            foreach(var pair in npcSources)
            {
                var lease=pair.Value;
                // Only the real matching49 commits a coherent enumeration.
                // Successful23 has already cleared AwaitBaseline, but still
                // needs this end marker before it can qualify linked health.
                var state=npcStates?[pair.Key];if(!lease.Waiting && ReferenceEquals(lease.Source,source) && state!=null && flow.SeenNpc.Contains(pair.Key) && state.Snapshot==flow.Completed && ReferenceEquals(state.SnapshotSource,source))state.SnapshotComplete=true;
                if(lease.Waiting || !lease.AwaitBaseline || !ReferenceEquals(lease.Source,source))continue;
                if(!flow.SeenNpc.Contains(pair.Key) && observedNpcs!=null)
                {
                    observedNpcs[pair.Key].active=false;
                    // An ordered complete enumeration can confirm absence.
                    // Keep source authority without inventing a decoded23 or
                    // repeatedly requesting a body that is actually inactive.
                    if(lease.InterestRetired || lease.FilteredCandidate){lease.InterestRetired=lease.FilteredCandidate=false;lease.InterestInside=true;lease.InactiveBaseline=true;}
                }
                lease.AwaitBaseline=false;
            }
            flow.SeenNpc.Clear();
        }
        private void FlushSourceRequests()
        {
            FlushSource(null);foreach(var a in actors.Values)if(a.Ready && !a.Closing && a.Connection!=null)FlushSource(a);
        }
        private void FlushSource(Actor a)
        {
            var flow=Flow(a);if(!flow.Requested || flow.Outstanding || flow.Snapshot)return;flow.Requested=false;flow.Outstanding=true;flow.Sent++;
            if (a != null)
            {
                if (a.Connection.TrySend(CompanionConnection.Packet(154))) flow.Pings.Enqueue(flow.Sent);
                else { flow.Sent--; flow.Requested = true; flow.Outstanding = false; }
                return;
            }
            issuingPrimaryBarrier=true;try{NetMessage.SendData(154);}finally{issuingPrimaryBarrier=false;}
        }
        private void ClearWorldSources()
        {fishingEchoes.Clear();ClearNpcHitState();RetireSiteQueries(null);npcSources.Clear();terrainRequested.Clear();terrainTurn.Clear();projectileSources.Clear();observedNpcs=null;npcStates=null;npcDependencies.Clear();observedWallHead=-1;observationStep=UInt32.MaxValue;primarySource.Pings.Clear();primarySource.SeenNpc.Clear();primarySource.Sent=primarySource.Completed=0;primarySource.Snapshot=primarySource.Requested=primarySource.Outstanding=false;}
    }
}
