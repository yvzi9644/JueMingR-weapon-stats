using System;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Combat;
using JueMingR.TerrariaHost.Recovery;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal struct CompanionAttackChoice
    {
        internal NPC Target;
        internal int TargetGeneration, Slot, Type, Prefix;
        internal Item Weapon;
        internal bool CloseCombat;
        internal int Damage;
        internal float Score;

        internal bool SameWeapon(Player body)
        {
            return Weapon != null && ReferenceEquals(Weapon, body.inventory[Slot]) &&
                Weapon.type == Type && Weapon.prefix == Prefix && !Weapon.IsAir;
        }

        internal bool SamePair(CompanionAttackChoice other)
        {
            return ReferenceEquals(Target,other.Target) && TargetGeneration==other.TargetGeneration && Slot==other.Slot &&
                ReferenceEquals(Weapon,other.Weapon) && Type==other.Type && Prefix==other.Prefix;
        }
    }

    internal struct CompanionAttackProof
    {
        internal CompanionAttackChoice Choice;
        internal AttackAmmoSnapshot Ammo;
        internal PredictionTerrain.CellLease Terrain;
        internal HostAttackReachability Reachability;
        internal Vector2 Point, Origin, Position, Velocity;
        internal uint Tick;
        internal long Revision;
    }

    internal struct CompanionAttackRejection
    {
        internal Item Weapon;
        internal int Type, Prefix;
        internal uint Until;
    }

    internal struct CompanionAttackProbeWait
    {
        internal CompanionAttackOpportunity Opportunity;
        internal PredictionTerrain.CellLease Sight, Forecast;
        internal uint Tick;
        internal int TerrainEdit, Facing, TargetWidth, TargetHeight;
    }

    internal struct CompanionShotCheck
    {
        internal CompanionAttackChoice Choice;
        internal CompanionShotGeometry Geometry;
        internal Vector2 Origin, TargetPosition, Point;
        internal Rectangle TargetBounds;
        internal HostAttackReachability Opening;
        internal float Gravity, Rotation;
        internal int Facing;
    }

    internal sealed class CompanionCombatState
    {
        internal const int NearbyCapacity = 8;
        internal readonly NPC[] Nearby = new NPC[NearbyCapacity];
        internal readonly float[] Distances = new float[NearbyCapacity];
        internal readonly Vector2[] DirectOrigins = new Vector2[NearbyCapacity];
        internal readonly bool[] DirectKnown = new bool[NearbyCapacity], DirectClear = new bool[NearbyCapacity];
        internal readonly int[] Preferences = new int[CompanionBehavior.MaxMainWeapons];
        internal readonly PredictionTerrain DirectTerrain = new PredictionTerrain();
        internal readonly PredictionTerrain ShotTerrain = new PredictionTerrain();
        internal uint ShotTerrainTick = UInt32.MaxValue;
        internal readonly CompanionShotCheck[] ShotChecks = new CompanionShotCheck[12];
        internal int ShotCheckCount;
        internal int ActiveSlot = -1, InventoryCursor, ProbeCursor;
        internal int LastSlot = -1, TurretCount;
        internal Item LastWeapon;
        internal Projectile ControlledShot;
        internal uint SelectedTick, SummonCountTick = UInt32.MaxValue;
        internal float OccupiedMinionSlots;
        internal int NearbyCount, NearbyOffset;
        internal CompanionAttackChoice Choice, ReadyChoice, Hand, Pursuit;
        internal CompanionAttackChoice Probe;
        internal CompanionAttackChoice InspectSwing;
        internal CompanionAttackChoice PendingPreferredTrial;
        internal Item ExaminedSwing;
        internal CompanionAttackChoice Armed;
        internal CompanionAttackUse ActiveUse;
        internal uint UseSerial;
        internal readonly CompanionAttackUse[] Uses = new CompanionAttackUse[12];
        internal readonly CompanionAttackOpportunity[] Misses = new CompanionAttackOpportunity[6];
        internal CompanionAttackOpportunity LastContact;
        internal CompanionAttackOpportunity LastPreferredTrial;
        internal int MissCursor;
        internal bool StartedAttack => ActiveUse != null;
        internal uint NextSummon;
        internal readonly CompanionAttackRejection[] Rejections=new CompanionAttackRejection[CompanionBehavior.MainInventorySlots];
        internal readonly CompanionAttackProof[] Proofs = new CompanionAttackProof[4];
        internal int ProofCursor;
        internal readonly CompanionAttackProbeWait[] ProbeWaits = new CompanionAttackProbeWait[4];
        internal int ProbeWaitCursor;
#if DEBUG
        internal int CandidateSweeps, PairProbes, NativeAdmissions, BasicShotReplays;
#endif

        internal void ResetHand()
        {
            ActiveSlot = -1;
            Hand = default(CompanionAttackChoice);
        }

        internal void Reset()
        {
            ResetHand();
            Choice = ReadyChoice = Pursuit = Probe = default(CompanionAttackChoice);
            InspectSwing = default;
            PendingPreferredTrial = default;
            ExaminedSwing = null;
            Armed = default;
            ActiveUse = null;
            Array.Clear(Uses, 0, Uses.Length);
            Array.Clear(Misses, 0, Misses.Length);
            LastContact = default;
            LastPreferredTrial = default;
            MissCursor = 0;
            Array.Clear(Proofs,0,Proofs.Length);ProofCursor=0;
            Array.Clear(ProbeWaits, 0, ProbeWaits.Length);ProbeWaitCursor=0;
            Array.Clear(Rejections,0,Rejections.Length);NextSummon=0;
            ControlledShot=null;
            LastSlot=-1;LastWeapon=null;SummonCountTick=UInt32.MaxValue;
            NearbyCount = InventoryCursor = ProbeCursor = NearbyOffset = 0;
            Array.Clear(Nearby, 0, Nearby.Length);
        }

        internal void Reject(CompanionAttackChoice choice,uint tick)
        {
            // Independent slots retain their own refusal briefly. Otherwise
            // two rejected weapons could alternate and starve a legal third.
            Rejections[choice.Slot]=new CompanionAttackRejection { Weapon=choice.Weapon,Type=choice.Type,Prefix=choice.Prefix,Until=tick+20 };
        }
    }

    internal sealed partial class HostCompanions
    {
        private const int CompanionCombatRadius = 1600;
        private const int FallbackWeaponsPerSweep = 5;
        private const uint ParkedProbeInterval = 8;
        private static readonly Func<Projectile, float> ReadMinionSlots = BindMinionSlots();
        private static readonly AccessTools.FieldRef<Item, int> LegacyItemWidth = BindItemDimension("width");
        private static readonly AccessTools.FieldRef<Item, int> LegacyItemHeight = BindItemDimension("height");

        private static Func<Projectile, float> BindMinionSlots()
        {
            // 1.4.6 stores integral slot costs, while 1.4.5.8 uses Single.
            // Bind once so neither CLR nor the scan accesses the wrong type.
            var field = typeof(Projectile).GetField("minionSlots");
            if (field?.FieldType == typeof(int))
            {
                var read = AccessTools.FieldRefAccess<Projectile, int>(field);
                return shot => read(shot);
            }
            if (field?.FieldType == typeof(float))
            {
                var read = AccessTools.FieldRefAccess<Projectile, float>(field);
                return shot => read(shot);
            }
            return null;
        }

        private static AccessTools.FieldRef<Item, int> BindItemDimension(string name)
        {
            var field = typeof(Item).GetField(name);
            return field?.FieldType == typeof(int) ? AccessTools.FieldRefAccess<Item, int>(field) : null;
        }

        private bool TargetCurrent(Actor a, NPC target, int generation)
        {
            return target != null && target.whoAmI >= 0 && target.whoAmI < Main.maxNPCs &&
                ReferenceEquals(Main.npc[target.whoAmI], target) && target.generation == generation &&
                ((CombatSelection.Receives(target, false) && !target.townNPC && !NPCID.Sets.IsTownPet[target.type] &&
                    !NPCID.Sets.CountsAsCritter[target.type]) || TaskLacewingTarget(a,target,generation) || AreaCombatTarget(a,target,generation)) &&
                TaskAllowsTarget(a, target, generation) &&
                ObservedNpcCombatReady(target) && !PredictionDead(a, target) &&
                ((a.Fishing?.Threats ?? OrderOf(a)?.Threats)?.Contains(target, generation) ?? true) &&
                Vector2.DistanceSquared(a.Body.Center, target.Center + target.netOffset) <= CompanionCombatRadius * CompanionCombatRadius;
        }

        private static bool DoesStaySummoned(Item item)
        { return item.sentry || item.summon && item.shoot > 0 && !ProjectileID.Sets.IsAWhip[item.shoot]; }

        private static bool RoomToSummon(Actor a,Item item)
        {
            if (!DoesStaySummoned(item)) return true;
            var body=a.Body;var state=a.Combat;
            if (Main.GameUpdateCount < state.NextSummon || !ContentSamples.ProjectilesByType.TryGetValue(item.shoot, out var sample)) return false;
            int slots = item.sentry ? 0 : ItemID.Sets.StaffMinionSlotsRequired[item.type];
            if (item.sentry ? body.maxTurrets <= 0 || !sample.sentry : !sample.minion || slots <= 0 || ReadMinionSlots == null) return false;
            // Read the two owner capacities once per tick without invoking
            // DespawnMinionsOverCap, which may kill an existing summon.
            if (state.SummonCountTick != Main.GameUpdateCount)
            {
                state.SummonCountTick = Main.GameUpdateCount;
                state.OccupiedMinionSlots = 0;
                state.TurretCount = 0;
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    var shot = Main.projectile[i];
                    if (shot == null || !shot.active || shot.owner != body.whoAmI) continue;
                    if (shot.sentry) state.TurretCount++;
                    if (ReadMinionSlots != null) state.OccupiedMinionSlots += Math.Max(0f, ReadMinionSlots(shot));
                }
            }
            return item.sentry ? state.TurretCount < body.maxTurrets : state.OccupiedMinionSlots + slots <= body.maxMinions;
        }

        private bool LegalResources(Actor a,int slot,Item item,out int manaCost,bool afterShapeExit=false)
        {
            manaCost = 0;
            if (!CompanionItemRules.AutomaticWeapon(item) || !afterShapeExit && a.Body.noItems || a.Body.CCed ||
                a.Body.silence && item.mana > 0 || !AttackSourceAvailable(a,slot)) return false;
            var rejected=a.Combat.Rejections[slot];
            if(ReferenceEquals(rejected.Weapon,item) && rejected.Type==item.type && rejected.Prefix==item.prefix && Main.GameUpdateCount<rejected.Until)return false;
            if(item.useAmmo>0)
            {
                var ammo=AttackAmmoSnapshot.Source(a.Body,item);
                if(ammo==null || !AttackSourceAvailable(a,Array.IndexOf(a.Body.inventory,ammo)) || TerrainShotRestricted(item, ammo))return false;
            }
            else if (TerrainShotRestricted(item, null)) return false;
            if (!RoomToSummon(a,item)) return false;
            manaCost = PotionRecovery.ManaCost(a.Body, item);
            return manaCost <= a.Body.statManaMax2;
        }

        private bool AttackSourceAvailable(Actor a,int slot)
        {
            var items=a.Body.inventory;
            return slot>=0 && slot<58 && !a.Body.inventoryChestStack[slot] &&
                itemDraft?.DependsOn(items,slot)!=true && !SupplySlotBlocked(a.Body,items,slot);
        }

        private bool CanNativeMana(Actor a)
        {
            Player body=a.Body;
            // ManaV2's pure prediction accepts an empty cost by slowing the
            // cast. An accessory is a recovery source only with a potion the
            // same native QuickMana hook can actually use for this actor.
            return body.manaFlower && !body.cursed && !body.CCed && body.manaPotionDelay<=0 && a.Supplies.ManaFrame!=Main.GameUpdateCount &&
                ChooseQuick(a,CompanionSupplyKind.Mana,nativeMana:true).Found;
        }

        private static float WeaponRange(Player player, Item item)
        {
            // Conservative basic range for hand hits, whips and thrusts. More
            // involved projectiles can still prove reach with their real solver.
            if (item.shoot <= 0)
            {
                // Melee geometry in 1.4.6 starts with the draw frame. Keep the
                // minimum reach while the asset is unavailable to this client.
                int size;
                if (LegacyItemWidth != null && LegacyItemHeight != null) size = Math.Max(LegacyItemWidth(item), LegacyItemHeight(item));
                else
                {
                    if (Main.dedServ || Main.instance == null || TextureAssets.Item[item.type]?.IsLoaded != true) return 44;
                    var frame = Item.GetDrawHitbox(item.type, player);
                    size = Math.Max(frame.Width, frame.Height);
                }
                return MathHelper.Clamp(size * player.GetAdjustedItemScale(item) + 8, 44, 96);
            }
            if (item.sentry) return 420;
            if (DoesStaySummoned(item)) return 660;
            if (HostFlailAttack.Weapon(item)) return HostFlailAttack.ThrowRange(player,item);
            // Native short swords emit a bounded owner-centred stab (AI161),
            // even though their inventory role carries an actual projectile.
            if (HostMeleeAttack.Rapier(item.shoot)) return MathHelper.Clamp(item.shootSpeed*14+20,44,118);
            if (ProjectileID.Sets.IsAWhip[item.shoot]) return MathHelper.Clamp(item.shootSpeed * item.useAnimation * 1.4f, 76, 220);
            if (ContentSamples.ProjectilesByType.TryGetValue(item.shoot, out var projectile) && projectile.aiStyle == 19) return 96;
            if (HostYoyoNavigation.Weapon(item)) return ProjectileID.Sets.YoyosMaximumRange[item.shoot];
            return CompanionCombatRadius;
        }

        private static float DistanceToReceiveBox(Player player, NPC target)
        {
            Vector2 position = target.position + target.netOffset, center = player.Center;
            float dx = center.X - MathHelper.Clamp(center.X, position.X, position.X + target.width);
            float dy = center.Y - MathHelper.Clamp(center.Y, position.Y, position.Y + target.height);
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private CompanionAttackProof ReadAttackProof(Actor a, CompanionAttackChoice choice)
        {
            var target = choice.Target;
            foreach(var proof in a.Combat.Proofs)
            {
                if(proof.Reachability==HostAttackReachability.Unknown || !proof.Choice.SamePair(choice))continue;
                // A short negative can prevent repeated ranking of a known
                // blocked shot. A positive is a narrower real hand lease.
                uint age=Main.GameUpdateCount-proof.Tick;
                if(age>(proof.Reachability==HostAttackReachability.Reachable?1U:6U) ||
                    proof.Revision!=NpcObservationRevision(target) || proof.Position!=target.Center+target.netOffset || proof.Velocity!=target.velocity ||
                    proof.Origin!=HostAttackModels.LaunchOrigin(a.Body,choice.Weapon) || !proof.Terrain.Current || !proof.Ammo.IdentityMatches(a.Body,choice.Weapon))continue;
                return proof;
            }
            return default(CompanionAttackProof);
        }

        private void RememberAttackProof(Actor a,CompanionAttackChoice choice,HostAttackSolution result,PredictionTerrain.CellLease terrain)
        {
            if(result.Reachability==HostAttackReachability.Unknown || terrain==null)return;
            var ammo=AttackAmmoSnapshot.Capture(a.Body,choice.Weapon);
            if(ammo==null)return;
            var target=choice.Target;
            var state=a.Combat;
            int index=0;
            while(index<state.Proofs.Length && !state.Proofs[index].Choice.SamePair(choice))index++;
            if(index==state.Proofs.Length){index=state.ProofCursor;state.ProofCursor=(index+1)%state.Proofs.Length;}
            state.Proofs[index]=new CompanionAttackProof {Choice=choice,Ammo=ammo,Terrain=terrain,Reachability=result.Reachability,
                Point=result.Point,Origin=HostAttackModels.LaunchOrigin(a.Body,choice.Weapon),Position=target.Center+target.netOffset,
                Velocity=target.velocity,Tick=Main.GameUpdateCount,Revision=NpcObservationRevision(target)};
        }

        private bool AttackLine(Actor a, CompanionAttackChoice choice, CompanionShotGeometry geometry, out Vector2 point,
            out bool proven, int nearbyIndex = -1, bool automatic = true)
        {
            point = choice.Target.Center + choice.Target.netOffset;
            proven = false;
            if (automatic && AttackOpportunityExhausted(a, choice)) return false;
            var proof=ReadAttackProof(a,choice);
            if(proof.Reachability==HostAttackReachability.Blocked)return false;
            if(proof.Reachability==HostAttackReachability.Reachable){point=proof.Point;return proven=true;}
            var player = a.Body;
            float range=WeaponRange(player,choice.Weapon);
            // Enter a close-range hand slightly inside its valid reach. This
            // margin prevents a stationary boundary from alternating slots.
            if(choice.CloseCombat && a.Combat.LastSlot!=choice.Slot)range-=4;
            if (DistanceToReceiveBox(player, choice.Target) > range) return false;
            var state=a.Combat;
            if (CompanionItemRules.ContactSwing(choice.Weapon))
            {
                state.DirectTerrain.Reset();
                var swing = a.Behavior.Swing.ActorOpening(player, choice.Weapon, choice.Target, player.position, state.DirectTerrain);
                // An unloaded frame can take one trial once the hand is
                // selected. Real frames always govern subsequent attempts.
                return (proven = swing == HostAttackReachability.Reachable) || swing == HostAttackReachability.Unknown;
            }
            if (geometry.KnownFamily)
            {
                if (state.ShotTerrainTick != Main.GameUpdateCount)
                {
                    state.ShotTerrain.Reset();
                    state.ShotTerrainTick = Main.GameUpdateCount;
                    state.ShotCheckCount = 0;
                }
                // A precise basic result does not depend on the NPC sample
                // revision. Freshness still governs the optional trajectory.
                return proven = BasicShotOpening(state, player, choice, geometry, out point) == HostAttackReachability.Reachable;
            }
            // Sky births need their own solver. Neither an obstructed hand
            // ray nor a clear hand ray describes a projectile born above.
            if (HostSkyAttack.Handles(choice.Weapon.type)) return false;
            // These hands produce an autonomous entity or place one at the
            // cursor. Their native placement gate still runs at ItemCheck.
            proven = DoesStaySummoned(choice.Weapon) || CurrentNativeContact(a, choice);
            Vector2 origin = choice.Weapon.shoot > 0 ? HostAttackModels.LaunchOrigin(player, choice.Weapon) : player.Center;
            if (nearbyIndex<0) return HostAttackAim.ActorDirectLine(state.DirectTerrain, origin, point);
            if (!state.DirectKnown[nearbyIndex] || state.DirectOrigins[nearbyIndex]!=origin)
            {
                state.DirectClear[nearbyIndex]=HostAttackAim.ActorDirectLine(state.DirectTerrain,origin,point);
                state.DirectOrigins[nearbyIndex]=origin;state.DirectKnown[nearbyIndex]=true;
            }
            return state.DirectClear[nearbyIndex];
        }

        private static HostAttackReachability BasicShotOpening(CompanionCombatState state, Player player,
            CompanionAttackChoice choice, CompanionShotGeometry geometry, out Vector2 point)
        {
            Vector2 origin = HostAttackModels.LaunchOrigin(player, choice.Weapon);
            Vector2 targetPosition = choice.Target.position + choice.Target.netOffset;
            var bounds = choice.Target.Hitbox;
            for (int i = 0; i < state.ShotCheckCount; i++)
            {
                var check = state.ShotChecks[i];
                if (!check.Choice.SamePair(choice) || !check.Geometry.SameShot(geometry) || check.Origin != origin ||
                    check.TargetPosition != targetPosition || check.TargetBounds != bounds || check.Gravity != player.gravDir ||
                    check.Rotation != player.fullRotation || check.Facing != player.direction) continue;
                point = check.Point;
                return check.Opening;
            }
#if DEBUG
            state.BasicShotReplays++;
#endif
            var result = geometry.Opening(player, choice.Target, state.ShotTerrain, Vector2.Zero, out point);
            if (state.ShotCheckCount < state.ShotChecks.Length)
                state.ShotChecks[state.ShotCheckCount++] = new CompanionShotCheck
                {
                    Choice = choice, Geometry = geometry, Origin = origin, TargetPosition = targetPosition, TargetBounds = bounds,
                    Gravity = player.gravDir, Rotation = player.fullRotation, Facing = player.direction, Point = point, Opening = result
                };
            return result;
        }

        private bool CurrentAttack(Actor a, CompanionAttackChoice choice, out int manaCost, out Vector2 point, bool afterShapeExit = false)
        { return CurrentAttack(a, choice, out manaCost, out point, out _, afterShapeExit); }

        private bool CurrentAttack(Actor a, CompanionAttackChoice choice, out int manaCost, out Vector2 point,
            out bool proven, bool afterShapeExit = false)
        {
            manaCost = 0; point = a.Body.Center; proven = false;
            return choice.SameWeapon(a.Body) && TargetCurrent(a, choice.Target, choice.TargetGeneration) && AreaCombatWeapon(a,choice.Target,choice.Weapon) &&
                LegalResources(a,choice.Slot,choice.Weapon,out manaCost,afterShapeExit) &&
                AttackLine(a, choice, new CompanionShotGeometry(a.Body, choice.Weapon), out point, out proven);
        }

        private void NearbyTargets(Actor a)
        {
            var state = a.Combat;
            state.NearbyCount = 0;
            Array.Clear(state.DirectKnown,0,state.DirectKnown.Length);
#if DEBUG
            state.CandidateSweeps++;
#endif
            // Keep the closest seven plus a rotating farther candidate when
            // many enemies are present. A crowded wall cannot starve every
            // farther opening, while the per-weapon pair count stays bounded.
            NPC extra = null;
            int start = state.NearbyOffset;
            var fishing = a.Fishing?.Threats ?? OrderOf(a)?.Threats;
            if (fishing == null) state.NearbyOffset = (start + 17) % Main.maxNPCs;
            const int nearestCount = CompanionCombatState.NearbyCapacity - 1;
            for (int i = 0; i < (fishing?.Count ?? Main.maxNPCs); i++)
            {
                var target = fishing == null ? Main.npc[(i + start) % Main.maxNPCs] : fishing[i];
                if (!TargetCurrent(a, target, target?.generation ?? 0)) continue;
                float distance = DistanceToReceiveBox(a.Body, target);
                int index = Math.Min(state.NearbyCount, nearestCount);
                while (index > 0 && distance < state.Distances[index - 1]) index--;
                if (index == nearestCount) { if (extra == null) extra = target; continue; }
                if (state.NearbyCount == nearestCount && extra == null) extra = state.Nearby[nearestCount - 1];
                if (state.NearbyCount < nearestCount) state.NearbyCount++;
                for (int j = state.NearbyCount - 1; j > index; j--)
                { state.Nearby[j] = state.Nearby[j - 1]; state.Distances[j] = state.Distances[j - 1]; }
                state.Nearby[index] = target; state.Distances[index] = distance;
            }
            if (extra != null)
            {
                int index = state.NearbyCount++;
                state.Nearby[index] = extra; state.Distances[index] = DistanceToReceiveBox(a.Body, extra);
            }
        }

        private void ChooseAttacks(Actor a, CompanionBehavior preferences, bool afterShapeExit)
        {
            var state = a.Combat;
            NearbyTargets(a);
            var desired = default(CompanionAttackChoice);
            var ready = default(CompanionAttackChoice);
            var trial = default(CompanionAttackChoice);
            state.Pursuit = default(CompanionAttackChoice);
            state.Probe = default(CompanionAttackChoice);
            state.InspectSwing = default;
            state.PendingPreferredTrial = default;
            if (state.NearbyCount == 0) { state.Choice = state.ReadyChoice = desired; return; }

            int probeOrder = Int32.MaxValue;
            int[] main = state.Preferences;
            MapWeaponSlots(a.Body, preferences.MainWeapons, main);
            for (int i = 0; i < preferences.MainWeapons.Length; i++)
                EvaluateWeapon(a, main[i], afterShapeExit, ref desired, ref ready, ref trial, ref probeOrder);
            var preferred = desired;
            var preferredTrial = trial;

            // Even when the preferred plan needs mana, have a legal fallback
            // available if the actual native restoration cannot cover its fee.
            if (ready.Weapon == null)
            {
                int retain = state.ReadyChoice.Weapon != null ? state.ReadyChoice.Slot : state.Choice.Weapon != null ? state.Choice.Slot : -1;
                if (retain >= 0 && Array.IndexOf(main, retain, 0, preferences.MainWeapons.Length) < 0)
                    EvaluateWeapon(a, retain, afterShapeExit, ref desired, ref ready, ref trial, ref probeOrder);
                int eligible = 0;
                for (int checkedSlots = 0; checkedSlots < CompanionBehavior.MainInventorySlots && eligible < FallbackWeaponsPerSweep; checkedSlots++)
                {
                    int slot = state.InventoryCursor;
                    state.InventoryCursor = (state.InventoryCursor + 1) % CompanionBehavior.MainInventorySlots;
                    if (slot == retain || Array.IndexOf(main, slot, 0, preferences.MainWeapons.Length) >= 0 ||
                        !CompanionItemRules.AutomaticWeapon(a.Body.inventory[slot])) continue;
                    eligible++;
                    EvaluateWeapon(a, slot, afterShapeExit, ref desired, ref ready, ref trial, ref probeOrder);
                }
            }

            var probe = state.Probe;
            if (probe.Weapon != null)
            {
                bool mainProbe = Array.IndexOf(main, probe.Slot, 0, preferences.MainWeapons.Length) >= 0;
                state.ProbeCursor = (probe.Slot * CompanionCombatState.NearbyCapacity +
                    Array.IndexOf(state.Nearby, probe.Target, 0, state.NearbyCount) + 1) %
                    (CompanionBehavior.MainInventorySlots * CompanionCombatState.NearbyCapacity);
                var live = state.ActiveUse?.Choice ?? default;
                // The native controller already owns an in-progress action
                // while its receiver remains legal. ItemCheck plans its live
                // shot phase. An optional new-hand forecast in this phase
                // cannot replace that paid action.
                bool keepsController = a.Body.channel && live.SameWeapon(a.Body) &&
                    ControlledShot(a, live.Weapon) != null && CurrentAttack(a, live, out _, out _);
                if (!keepsController && LegalResources(a, probe.Slot, probe.Weapon, out int manaCost, afterShapeExit))
                {
                    bool improvesPreferred = mainProbe && BetterAttack(preferred, probe);
                    bool improvesDesired = BetterAttack(desired, probe);
                    bool improvesReady = manaCost <= a.Body.statMana &&
                        (mainProbe || preferred.Weapon == null || ready.Weapon == null) && BetterAttack(ready, probe);
                    // A new-hand forecast still discovers curves and remote
                    // births when its outcome can alter this sweep's ranking.
                    bool parkedWithoutHand = desired.Weapon == null && trial.Weapon == null && a.Body.velocity.LengthSquared() <= 1;
                    if ((improvesPreferred || improvesDesired || improvesReady) && TryProbeAttack(a, probe, parkedWithoutHand))
                    {
                        if (improvesPreferred) preferred = probe;
                        if (improvesDesired) desired = probe;
                        if (improvesReady) ready = probe;
                    }
                }
            }
            state.Choice = preferred.Weapon != null ? preferred : desired.Weapon != null ? desired :
                preferredTrial.Weapon != null ? preferredTrial : trial;
            state.ReadyChoice = ready;
            // A favorable but unmeasured main hand can spend one native
            // release edge in this physical opportunity. A fallback having
            // a cheaper proof must not starve the main hand indefinitely.
            // Confirmed blocks and the ordinary fallback remain available.
            if (preferred.Weapon == null && ready.Weapon != null && preferredTrial.Weapon?.shoot > 0 &&
                !afterShapeExit && CurrentAttack(a, preferredTrial, out int trialMana, out _) &&
                trialMana <= a.Body.statMana && CanTryPreferredHand(a, preferredTrial))
                state.Choice = state.PendingPreferredTrial = preferredTrial;
            // A weaker already-loaded fallback must not hide a stronger
            // cold tool before its real swing frame has been observed.
            var inspection = preferredTrial.Weapon != null ? preferredTrial :
                preferred.Weapon == null && CompanionItemRules.MeleeTool(trial.Weapon) && BetterAttack(desired,trial) ? trial :
                state.Choice.Weapon == null ? state.Pursuit : default;
            var unmeasured = inspection.Weapon;
            if (unmeasured != null && CompanionItemRules.ContactSwing(unmeasured) &&
                !a.Behavior.Swing.HasActorFrame(unmeasured) && !ReferenceEquals(state.ExaminedSwing, unmeasured))
                state.InspectSwing = inspection;
        }

        private void EvaluateWeapon(Actor a, int slot, bool afterShapeExit, ref CompanionAttackChoice desired, ref CompanionAttackChoice ready,
            ref CompanionAttackChoice trial, ref int probeOrder)
        {
            if (slot < 0) return;
            var weapon = a.Body.inventory[slot];
            int manaCost;
            if (!LegalResources(a,slot,weapon,out manaCost,afterShapeExit)) return;
            bool missingMana = manaCost > a.Body.statMana;
            var state = a.Combat;
            var geometry = new CompanionShotGeometry(a.Body, weapon);
            int pairCount = CompanionBehavior.MainInventorySlots * CompanionCombatState.NearbyCapacity;
            float range = WeaponRange(a.Body, weapon);
            int damage = a.Body.GetWeaponDamage(weapon);
            for (int i = 0; i < state.NearbyCount; i++)
            {
                var target = state.Nearby[i];
                if (!AreaCombatWeapon(a,target,weapon)) continue;
                float distance = state.Distances[i];
                // Distance is primary. Close-range fit and the current hand
                // give only a modest margin, preventing equal-score swaps.
                bool close = range <= 220 || HostFlailAttack.Weapon(weapon);
                float score = distance + (!close && distance < 92 ? 18 : 0) + (missingMana ? 8 : 0);
                if (ReferenceEquals(target, a.Target) && a.TargetGeneration == target.generation) score -= 10;
                if (state.LastSlot==slot && ReferenceEquals(state.LastWeapon,weapon))
                    score-=Main.GameUpdateCount-state.SelectedTick<12?22:14;
                var candidate = new CompanionAttackChoice { Target = target, TargetGeneration = target.generation, Slot = slot,
                    Weapon = weapon, Type = weapon.type, Prefix = weapon.prefix, CloseCombat = close, Score = score, Damage = damage };
                Prefer(ref state.Pursuit, candidate);
                bool opening = false;
                bool ranked = false;
                if ((BetterAttack(desired, candidate) || !missingMana && BetterAttack(ready, candidate)) &&
                    AttackLine(a, candidate, geometry, out _, out bool proven, i))
                {
                    opening = true;
                    if (proven)
                    {
                        Prefer(ref desired, candidate);
                        if (!missingMana) Prefer(ref ready, candidate);
                        ranked = true;
                    }
                    else Prefer(ref trial, candidate);
                }
                // This candidate is already admitted to the ordinary ranking
                // with current proof. A second forecast cannot improve its
                // score; ItemCheck still revalidates the actual paid hand.
                if (ranked || weapon.shoot <= 0 || DoesStaySummoned(weapon) || distance > Math.Max(160, range) || !FreshNpcObservation(target) ||
                    !NpcTilePhysicsKnown(target) || AttackOpportunityExhausted(a, candidate) ||
                    (!opening && a.Body.velocity.LengthSquared() <= 1 && ParkedProbeWaiting(a, candidate)) ||
                    ReadAttackProof(a,candidate).Reachability!=HostAttackReachability.Unknown)continue;
                int index = slot * CompanionCombatState.NearbyCapacity + i;
                int order = (index - state.ProbeCursor + pairCount) % pairCount;
                if (order < probeOrder) { state.Probe = candidate; probeOrder = order; }
            }
        }

        private Projectile ControlledShot(Actor a,Item weapon)
        {
            var shot=a.Combat.ControlledShot;
            return shot!=null && shot.active && shot.type==weapon.shoot && ReferenceEquals(ProjectileActor(shot),a) ? shot:null;
        }

        private static void Prefer(ref CompanionAttackChoice best, CompanionAttackChoice choice)
        {
            if (BetterAttack(best, choice)) best = choice;
        }

        private static bool BetterAttack(CompanionAttackChoice best, CompanionAttackChoice candidate)
        {
            // Compare usable hands on the same receiver. The explicit
            // preference pass still owns its own ranking and first choice.
            if (best.Weapon != null && ReferenceEquals(best.Target,candidate.Target))
            {
                bool tool = CompanionItemRules.MeleeTool(candidate.Weapon), priorTool = CompanionItemRules.MeleeTool(best.Weapon);
                if (tool || priorTool)
                {
                    if (candidate.Damage != best.Damage) return candidate.Damage > best.Damage;
                    if (tool != priorTool) return !tool;
                }
            }
            return best.Weapon == null || candidate.Score < best.Score ||
                candidate.Score == best.Score && candidate.Slot < best.Slot;
        }

        private bool ParkedProbeWaiting(Actor actor, CompanionAttackChoice probe)
        {
            foreach (var wait in actor.Combat.ProbeWaits)
            {
                if (wait.Sight == null || Main.GameUpdateCount - wait.Tick >= ParkedProbeInterval ||
                    wait.TerrainEdit != 0 || wait.Facing != actor.Body.direction ||
                    !wait.Opportunity.Choice.SamePair(probe) || wait.TargetWidth != probe.Target.width ||
                    wait.TargetHeight != probe.Target.height) continue;
                var opportunity = ObserveOpportunity(actor, probe);
                opportunity.Immune = false;
                return wait.Opportunity.Same(opportunity) && wait.Sight.Current &&
                    (wait.Forecast == null || wait.Forecast.Current);
            }
            return false;
        }

        private void WaitForParkedProbe(Actor actor, CompanionAttackChoice probe, PredictionTerrain.CellLease terrain)
        {
            var state = actor.Combat;
            var sight = state.DirectTerrain;
            if (HostAttackAim.ActorDirectLine(sight, HostAttackModels.LaunchOrigin(actor.Body, probe.Weapon),
                probe.Target.Center + probe.Target.netOffset)) return;
            int index = 0;
            while (index < state.ProbeWaits.Length && !state.ProbeWaits[index].Opportunity.Choice.SamePair(probe)) index++;
            if (index == state.ProbeWaits.Length)
            {
                index = state.ProbeWaitCursor;
                state.ProbeWaitCursor = (index + 1) % state.ProbeWaits.Length;
            }
            // The optional search found no proof. Keep just a short retry
            // date, never a blocked result or permission to release. Actual
            // opening, movement, weapon and sampled tile changes wake it.
            // Unobserved changes can wait at most one short search interval.
            state.ProbeWaits[index] = new CompanionAttackProbeWait
            {
                Opportunity = ObserveOpportunity(actor, probe), Sight = sight.FreezeCells(),
                Forecast = terrain != null && terrain.Count <= 64 ? terrain : null,
                Tick = Main.GameUpdateCount, TerrainEdit = 0, Facing = actor.Body.direction,
                TargetWidth = probe.Target.width, TargetHeight = probe.Target.height
            };
        }

        private bool TryProbeAttack(Actor a, CompanionAttackChoice probe, bool parkedWithoutHand)
        {
            var state = a.Combat;
            HostAttackSolution result = default;
            PredictionTerrain.CellLease terrain = null;
            using (work.Enter(Main.GameUpdateCount))
            using (CombatPredictionWork.Limit(1))
            {
                if (!CombatPredictionWork.TryContinue()) return false;
                try
                {
#if DEBUG
                    state.PairProbes++;
#endif
                    NpcTrajectory timeline = null;
                    PredictionPlayerMotion? premise = null;
                    uint tick = 0, anchor = 0;
                    result = HostAttackAim.ActorSolution(a.Body, probe.Weapon, probe.Target, session, prediction, ref timeline,
                        ref terrain, true, NpcSampleTick(probe.Target), ref premise, ref tick, ref anchor);
                    RememberAttackProof(a,probe,result,terrain);
                }
                catch (CombatPredictionBudgetExceededException) { result = default; terrain = null; }
            }
            if (parkedWithoutHand && result.Reachability == HostAttackReachability.Unknown)
                WaitForParkedProbe(a, probe, terrain);
            return result.Reachability == HostAttackReachability.Reachable && result.HasPoint && terrain != null;
        }
    }
}
