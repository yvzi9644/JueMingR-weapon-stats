using System;
using System.IO;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Terraria;
using JueMingR.Features.Movement;
using JueMingR.Platform.Combat;

namespace JueMingR.TerrariaHost.Combat.Prediction
{
    // A conditional continuation of observed controls and movement parameters,
    // not Player.Update: no equipment reset, pickup, item use, attacks, switches,
    // tile destruction or new input edges. Geometry remains the original game.
    internal sealed class NativePlayerMotion
    {
        private struct Profile
        {
            internal bool Complex,AssistedJump;
            internal float DefaultGravity;
            internal MovementJumpPhase JumpPhase;
            internal byte ExtraGear;
            internal ulong GearIdentity;
        }
        private const byte ExtendedPhase=0x80, GearVersion=0x10, Merfolk=1, Flipper=2;
        private static readonly AccessTools.FieldRef<Player,float> legacyMinionSlots=BindLegacyMinionSlots();
        private readonly Profile[] profiles=new Profile[Main.maxPlayers];
        private readonly Player[] restoredPlayers=new Player[Main.maxPlayers];
        private int restoring;
        [ThreadStatic] private static NativePlayerMotion restored;
        internal int Quality { get; private set; }
        private static AccessTools.FieldRef<Player,float> BindLegacyMinionSlots()
        {
            var field=typeof(Player).GetField("slotsMinions");
            return field==null?null:AccessTools.FieldRefAccess<Player,float>(field);
        }
        private static void ResetMinionCounts(Player player)
        {
            player.numMinions=0;
            // Only the legacy replay accumulates slot usage during projectile
            // updates. 1.4.6 checks capacity separately from the minion rank.
            if(legacyMinionSlots!=null)legacyMinionSlots(player)=0;
        }
        // An observed stool anchor is a complex fixed-input condition, like
        // sitting. Do not invent ordinary gravity/jump while keeping its
        // expanded hitbox. A changed use bit is independently in Alignment.
        internal static int Mechanism(Player p)
        {return (p.mount.Active?1:0)|(p.grappling!=null && p.grappling.Length>0 && p.grappling[0]>=0?2:0)|(p.pulley?4:0)|(p.sitting.isSitting?8:0)|(p.dashDelay<0?16:0)|(p.wingTime>0 && p.controlJump?32:0)|(p.shimmering?64:0)|(p.tongued?128:0)|(p.portableStoolInfo.IsInUse?256:0);}
        private static bool SupportedHover(Player p)
        {return p.mount.Active && (p.mount.Type==Terraria.ID.MountID.WitchBroom || p.mount.Type==5) && !p.CCed && !p.pulley && !p.shimmering && !p.tongued && (p.grappling==null || p.grappling.Length==0 || p.grappling[0]<0);}
        internal static bool Conditional(Player p){var profile=Premise(p);return Mechanism(p)!=0 && !SupportedHover(p) || AssistedComplex(p,profile.AssistedJump);}
        private static bool AssistedComplex(Player p,bool assisted)
        {
            return assisted && (p.mount.Active || p.rocketBoots>0 || p.wingsLogic>0 || p.carpet ||
                p.hasJumpOption_Cloud || p.hasJumpOption_Sandstorm || p.hasJumpOption_Blizzard || p.hasJumpOption_Fart || p.hasJumpOption_Sail ||
                p.hasJumpOption_Unicorn || p.hasJumpOption_Santank || p.hasJumpOption_WallOfFleshGoat || p.hasJumpOption_Basilisk);
        }
        internal static bool AssistedOrdinarySpan(Player p,bool assisted)
        {
            // Equipment alone does not interrupt an existing held jump. A
            // carpet waits for jump==0; inactive boots and exhausted wings can
            // retain this prefix too. Active thrust or a possible rocket edge
            // and wing/boot fuel transfer already have unmodelled consumers.
            return assisted && !p.mount.Active && p.wingTime<=0 && p.carpetFrame==-1 && p.rocketDelay==0 &&
                // Reversed held wings use absolute positive Y for native
                // third gravity, even at zero wingTime. That is not the
                // ordinary held prefix implemented by this frozen motor.
                !(p.wingsLogic>0 && p.gravDir==-1) &&
                !(p.rocketBoots>0 && p.canRocket && p.rocketRelease && p.CanUseBootFlyingAbilities) &&
                !(p.wingsLogic>0 && p.rocketBoots>0 && (p.rocketTime>0 || p.empressBrooch));
        }
        internal static void Write(BinaryWriter writer,Player player)
        {
            var profile=Premise(player);
            // The native sentinel is grappling[0]; unused trailing capacity may
            // contain zero and does not mean projectile slot 0 is attached.
            // Complex in the decoded profile qualifies the motor at capture.
            // Alignment re-encoding derives it from THIS frame's mechanism;
            // only intent/phase/default gravity need the restored owning source.
            writer.Write(Mechanism(player)!=0 || AssistedComplex(player,profile.AssistedJump));
            // jumpSpeed is a shared scratch field last written by whichever
            // player updated last. Never treat it as this player's observation.
            writer.Write(profile.DefaultGravity);
            writer.Write(profile.AssistedJump);
            // Also written by PlayerPremise. The sandbox re-encodes this
            // frozen identity, never the worker's own equipment preferences.
            if(restored==null)CaptureExtraGear(player,ref profile);
            if(profile.ExtraGear==0){writer.Write((byte)profile.JumpPhase);return;}
            writer.Write((byte)((byte)profile.JumpPhase|ExtendedPhase));
            writer.Write(profile.ExtraGear);writer.Write(profile.GearIdentity);
        }
        private static void CaptureExtraGear(Player player,ref Profile profile)
        {
            if(!SocialEquipment.Enabled(player) && !SocialEquipment.ArmorEnabled(player) && !SocialEquipment.LoadoutsEnabled(player))return;
            // Only extra grants are missing from the native ten-slot page.
            // Rank, physical identity and prefix retire stale continuations
            // even when the old and new items give equal current run speed.
            ulong key=14695981039346656037UL;
            foreach(var entry in SocialEquipment.Enumerate(player))
            {
                if(entry.Rank==0)continue;
                int type=entry.Item.type;
                profile.ExtraGear|=GearVersion;
                if(NpcPredictionSource.GrantsMerfolk(type))profile.ExtraGear|=Merfolk;
                if(NpcPredictionSource.GrantsFlipper(type))profile.ExtraGear|=Flipper;
                int source=((entry.Rank*3+entry.Loadout)*3+entry.SourceLoadout)*20+entry.Slot;
                key=unchecked((key^(uint)source)*1099511628211UL);
                key=unchecked((key^((uint)type<<8|entry.Item.prefix))*1099511628211UL);
            }
            profile.GearIdentity=key;
        }
        private static Profile Premise(Player player)
        {
            if(restored!=null)
            {
                int slot=player.whoAmI;
                if(slot<0 || slot>=restored.profiles.Length || !ReferenceEquals(restored.restoredPlayers[slot],player))throw new InvalidDataException("Player movement profile identity.");
                return restored.profiles[slot];
            }
            long version;MovementJumpPhase phase;bool assisted=Movement.MovementJumpHost.ReadState(player,out version,out phase);
            return new Profile{DefaultGravity=Player.defaultGravity,AssistedJump=assisted,JumpPhase=phase};
        }
        internal void Read(BinaryReader reader,int slot)
        {
            var profile=new Profile{Complex=reader.ReadBoolean(),DefaultGravity=reader.ReadSingle(),AssistedJump=reader.ReadBoolean()};
            byte phase=reader.ReadByte();
            profile.JumpPhase=(MovementJumpPhase)(phase&~ExtendedPhase);
            if((phase&ExtendedPhase)!=0)
            {
                profile.ExtraGear=reader.ReadByte();
                if((profile.ExtraGear&~(Merfolk|Flipper))!=GearVersion)throw new InvalidDataException("Extended movement equipment version.");
                profile.GearIdentity=reader.ReadUInt64();
            }
            if(profile.JumpPhase>MovementJumpPhase.Coast || !profile.AssistedJump && profile.JumpPhase!=MovementJumpPhase.None)throw new InvalidDataException("Player jump phase premise.");
            if(!Finite(profile.DefaultGravity) || profile.DefaultGravity<0 || profile.DefaultGravity>128)throw new InvalidDataException("Player gravity premise.");
            profiles[slot]=profile;
            restoredPlayers[slot]=Main.player[slot];
        }
        // Alignment and native impact proofs re-encode player premises after
        // restoration. For this request only, their source is the frozen page,
        // never the live input owner (which does not exist in the worker).
        // Exact object binding prevents a same-slot clone or later live player
        // from borrowing that page. Different nested receivers restore the
        // prior scope. Instance occupancy spans the whole nesting lifetime:
        // A -> B -> A must refuse before clearing A's still-owned outer page.
        internal IDisposable UseRestoredProfiles(){return new RestoredScope(this);}
        private sealed class RestoredScope : IDisposable
        {
            private NativePlayerMotion owner;
            private readonly NativePlayerMotion prior;
            internal RestoredScope(NativePlayerMotion value)
            {
                owner=value;prior=restored;
                if(System.Threading.Interlocked.CompareExchange(ref owner.restoring,1,0)!=0)throw new InvalidOperationException("Player movement receiver reentry.");
                try{owner.Clear();restored=owner;}
                catch{System.Threading.Volatile.Write(ref owner.restoring,0);throw;}
            }
            public void Dispose()
            {
                if(owner==null)return;
                if(!ReferenceEquals(restored,owner))throw new InvalidOperationException("Player movement profile scope order.");
                restored=prior;
                try{owner.Clear();}
                finally{System.Threading.Volatile.Write(ref owner.restoring,0);owner=null;}
            }
        }
        internal void Begin(){Quality=0;}
        internal void Clear(){Array.Clear(profiles,0,profiles.Length);Array.Clear(restoredPlayers,0,restoredPlayers.Length);Quality=0;}
        internal void Advance()
        {
            using(NativeRandomSnapshot.Use("UpdatePlayers"))
                for(int slot=0;slot<Main.maxPlayers;slot++)
                {
                    var player=Main.player[slot];if(!player.active)continue;
                    bool inArea=HasUpdateArea(player);
                    // Player.Update expires the prior projectile phase's claim
                    // before its range/dead/ghost returns. The following NPC
                    // phase consumes it; guardian AI may then reassert it.
                    if(player.tankPet>=0){if(!player.tankPetReset)player.tankPetReset=true;else player.tankPet=-1;}
                    if(!inArea)continue;
                    // Native Player.Update decrements existing tags before its
                    // dead/ghost returns. It does not apply new future attacks.
                    player.TagEffectStack.Update();
                    if(player.ghost)continue;
                    // Native UpdateDead clears this aggregate; Ghost returns
                    // earlier and deliberately retains its distinct behavior.
                    if(player.dead){ResetMinionCounts(player);continue;}
                    profiles[slot]=Step(player,profiles[slot]);
                }
        }
        private static bool HasUpdateArea(Player player)
        {
            player.outOfRange=false;if(player.whoAmI==Main.myPlayer)return true;
            int x=(int)(player.position.X+player.width/2)/16,y=(int)(player.position.Y+player.height/2)/16;
            if(WorldGen.InWorld(x,y,4) && NativeTileBoundary.Read(x,y)!=null && NativeTileBoundary.Read(x-3,y)!=null && NativeTileBoundary.Read(x+3,y)!=null && NativeTileBoundary.Read(x,y-3)!=null && NativeTileBoundary.Read(x,y+3)!=null)return true;
            player.outOfRange=true;ResetMinionCounts(player);player.itemAnimation=0;player.netOffset=Vector2.Zero;return false;
        }
        private Profile Step(Player p,Profile profile)
        {
            if(p.width<1 || p.height<1 || p.width>512 || p.height>512 || p.gravDir!=1f && p.gravDir!=-1f || !Finite(p.gravity) || !Finite(p.maxFallSpeed) || !Finite(p.runAcceleration) || !Finite(p.runSlowdown) || !Finite(p.maxRunSpeed))throw new InvalidDataException("Player movement premise.");
            float speed;bool ordinaryBuffs=AdvanceBuffClocks(p,out speed);
            // The equipment makes the future handoff conditional, not every
            // already-started held jump. Stop this exact prefix BEFORE jump=1:
            // the native later flight consumers can run on that same action.
            bool ordinary=!profile.Complex || AssistedOrdinarySpan(p,profile.AssistedJump) && Mechanism(p)==0 && !p.portableStoolInfo.IsInUse && p.controlJump && !p.controlDown && p.jump>1 && p.velocity.Y!=0;
            // The ordinary reconstruction only understands ten functional
            // slots. For expanded gear retain the sampled movement parameters,
            // including prefix effects. No benefits run on the private player.
            if(ordinary && ordinaryBuffs && profile.ExtraGear==0)AdvanceOrdinarySpeed(p,speed);
            Vector2 old=p.position;
            // ResetEffects decays the observed gravity timer before the
            // original nearby-brain refresh. The brain page is a real player
            // movement dependency, not permission to freeze this timer.
            bool hadForcedGravity=p.forcedGravity>0;
            if(hadForcedGravity)p.forcedGravity--;
            if(NPC.brainOfGravity>=0 && NPC.brainOfGravity<Main.maxNPCs && Vector2.Distance(p.Center,Main.npc[NPC.brainOfGravity].Center)<4000f)p.forcedGravity=10;
            if(p.forcedGravity>0)p.gravDir=-1;
            else if(hadForcedGravity && !p.gravControl && !p.gravControl2)p.gravDir=1;
            bool hover=SupportedHover(p),broom=hover && p.mount.Type==Terraria.ID.MountID.WitchBroom;
            if(hover && p.velocity.Y==0)p.mount.FatigueRecovery();
            if(profile.Complex)Quality|=2;
            int appliedJumpHeight=0;
            if(ordinary || hover)
            {
                int jumpHeight;float jumpSpeed=MovementParameters(p,profile.DefaultGravity,out jumpHeight);
                if(hover)
                {
                    // Fixed .8 broom/bee movement uses mount parameters after
                    // equipment, before horizontal motion. Hover owns vertical
                    // acceleration AND its tiny position compensation; freezing
                    // velocity or rounding it to zero loses that contract.
                    p.runSlowdown=.2f;p.runAcceleration=p.mount.Acceleration;
                    p.maxRunSpeed=p.mount.RunSpeed;p.accRunSpeed=p.mount.DashSpeed;
                    p.autoJump=p.mount.AutoJump;
                    jumpSpeed=p.mount.JumpSpeed(p.velocity.X);jumpHeight=p.mount.JumpHeight(p.velocity.X);
                    if(p.sticky){jumpSpeed/=5f;jumpHeight/=10;}if(p.dazed){jumpSpeed/=2f;jumpHeight/=5;}
                    if(p.forcedGravity<=0)p.gravDir=1;
                }
                // Fixed sampled ordinary controls; retain reversal braking and
                // the native distinction between ground and air deceleration.
                bool cart=p.mount.Active && p.mount.Cart;
                if(p.chilled && p.oldStyleParkour)p.accRunSpeed=p.maxRunSpeed;
                float wind=0;
                if(p.windPushed && p.CanBePushedByWind())
                {wind=Math.Sign(Main.windSpeedCurrent)*.06f;if(Math.Abs(Main.windSpeedCurrent)>.5f)wind*=1.37f;if(p.velocity.Y!=0)wind*=1.5f;if(p.controlLeft || p.controlRight)wind=Math.Max(-.072f,Math.Min(.072f,wind*.8f));}
                if(p.trackBoost!=0){p.velocity.X=Math.Max(-p.maxRunSpeed,Math.Min(p.maxRunSpeed,p.velocity.X+p.trackBoost));p.trackBoost=0;}
                if(p.controlLeft && p.velocity.X>-p.maxRunSpeed)
                {if(!cart || p.velocity.Y==0){if(p.velocity.X>p.runSlowdown)p.velocity.X-=p.runSlowdown;p.velocity.X-=p.runAcceleration;}if(p.onWrongGround)p.velocity.X=p.velocity.X< -p.runSlowdown?p.velocity.X+p.runSlowdown:0;}
                else if(p.controlRight && p.velocity.X<p.maxRunSpeed)
                {if(!cart || p.velocity.Y==0){if(p.velocity.X< -p.runSlowdown)p.velocity.X+=p.runSlowdown;p.velocity.X+=p.runAcceleration;}if(p.onWrongGround)p.velocity.X=p.velocity.X>p.runSlowdown?p.velocity.X-p.runSlowdown:0;}
                else if(p.controlLeft && p.velocity.X> -p.accRunSpeed && p.dashDelay>=0)
                {if(p.velocity.Y==0 || p.wingsLogic>0 || p.mount.CanFly(p)){if(p.velocity.X>p.runSlowdown)p.velocity.X-=p.runSlowdown;p.velocity.X-=p.runAcceleration*0.2f;if(p.wingsLogic>0)p.velocity.X-=p.runAcceleration*0.2f;}if(p.onWrongGround)p.velocity.X=p.velocity.X<p.runSlowdown?p.velocity.X+p.runSlowdown:0;}
                else if(p.controlRight && p.velocity.X<p.accRunSpeed && p.dashDelay>=0)
                {if(p.velocity.Y==0 || p.wingsLogic>0 || p.mount.CanFly(p)){if(p.velocity.X< -p.runSlowdown)p.velocity.X+=p.runSlowdown;p.velocity.X+=p.runAcceleration*0.2f;if(p.wingsLogic>0)p.velocity.X+=p.runAcceleration*0.2f;}if(p.onWrongGround)p.velocity.X=p.velocity.X>p.runSlowdown?p.velocity.X-p.runSlowdown:0;}
                else if(cart && Math.Abs(p.velocity.X)>=1)
                {if(p.onWrongGround)p.velocity.X=p.velocity.X>p.runSlowdown?p.velocity.X-p.runSlowdown:p.velocity.X< -p.runSlowdown?p.velocity.X+p.runSlowdown:0;p.velocity.X=Math.Max(-p.maxRunSpeed,Math.Min(p.maxRunSpeed,p.velocity.X));}
                // Native friction also runs when held input has reached the
                // running limit; omitting it changes the speed-limit cycle.
                else if(p.velocity.Y==0 || !p.PortalPhysicsEnabled)
                {
                    float slowdown=p.velocity.Y==0?p.runSlowdown:p.runSlowdown*0.5f;
                    p.velocity.X=p.velocity.X>slowdown?p.velocity.X-slowdown:p.velocity.X< -slowdown?p.velocity.X+slowdown:0;
                }
                if(wind<0 && p.velocity.X>wind)p.velocity.X=Math.Max(wind,p.velocity.X+wind);
                if(wind>0 && p.velocity.X<wind)p.velocity.X=Math.Min(wind,p.velocity.X+wind);
                if(hover)
                {
                    if(p.controlUp && p.releaseUp && p.velocity.Y==0)p.velocity.Y=-(p.mount.Acceleration+p.gravity+.001f);
                    p.releaseUp=!p.controlUp;
                }
                appliedJumpHeight=jumpHeight;
                // The base above consumes old merfolk/fluid, then equipment
                // rebuilds swimming qualification before JumpMovement. Share
                // finite owning producers with the live scalar Source.
                bool flipper=(profile.ExtraGear&Flipper)!=0 || NpcPredictionSource.IndependentFlipper(p);
                p.merman=((profile.ExtraGear&Merfolk)!=0 || NpcPredictionSource.MerfolkEquipment(p)) && p.wet && !p.lavaWet && (!p.mount.Active || !p.mount.IsConsideredASlimeMount);
                p.accFlipper=flipper || p.merman || p.wet && p.ShouldFloatInWater;
                if(p.merman)p.releaseJump=true;
                bool justJumped=false;
                var phase=MovementJumpRules.Before(profile.JumpPhase,profile.AssistedJump,p.controlDown,p.velocity.Y*p.gravDir);
                bool water=p.wet && p.accFlipper && !cart;if(water)phase=MovementJumpPhase.None;
                // Only the supported ordinary subset reaches this simulated
                // Jump consumer. Live flight handoff remains conditional, so
                // Coast here still denotes its ordinary whole-update release.
                bool effectiveJump=MovementJumpRules.Effective(p.controlJump,phase);
                if(profile.AssistedJump && !p.controlDown && p.jump<=0 && (p.velocity.Y==0 || water) && !p.releaseJump && !(p.autoJump && p.velocity.Y==0))effectiveJump=false;
                int beforeJump=p.jump;
                bool candidate=profile.AssistedJump && !p.controlDown && !water && p.jump<=0 && p.velocity.Y==0 && effectiveJump;
                if(effectiveJump)
                {
                    if(p.jump>0){if(p.velocity.Y==0)p.jump=0;else{p.velocity.Y=-jumpSpeed*p.gravDir;if(p.merman && !cart){if(p.swimTime<=10)p.swimTime=30;}else p.jump--;}}
                    else if((p.velocity.Y==0 || p.wet && p.accFlipper && !cart) && (p.releaseJump || p.autoJump && p.velocity.Y==0)){p.velocity.Y=-jumpSpeed*p.gravDir;p.jump=jumpHeight;justJumped=true;if(p.wet && p.accFlipper && p.swimTime==0)p.swimTime=30;}
                    p.releaseJump=false;
                }
                else{p.jump=0;p.releaseJump=true;}
                profile.JumpPhase=MovementJumpRules.After(phase,candidate,beforeJump,p.jump,p.velocity.Y*p.gravDir);
                // Flight time resets after jump state, while fatigue recovery
                // occurs before horizontal parameters. Reordering these loses
                // the bee's real fatigue-driven speed and landing lifecycle.
                if(hover && ((p.velocity.Y==0 || p.sliding) && p.releaseJump || p.autoJump && justJumped))p.mount.ResetFlightTime(p);
                if(hover)p.mount.Hover(p);
                else{float gravity=p.gravity;if(p.slowFall && !p.TryingToHoverDown && !p.isPerformingJump_DownDash)gravity/=p.TryingToHoverUp?10:3;p.velocity.Y+=gravity*p.gravDir;}
                if(p.velocity.Y*p.gravDir>p.maxFallSpeed)p.velocity.Y=p.maxFallSpeed*p.gravDir;
                if(p.slowFall)
                {if(p.velocity.Y*p.gravDir>p.maxFallSpeed/3f && !p.TryingToHoverDown)p.velocity.Y=p.maxFallSpeed/3f*p.gravDir;if(p.velocity.Y*p.gravDir>p.maxFallSpeed/5f && p.TryingToHoverUp)p.velocity.Y=p.maxFallSpeed/10f*p.gravDir;}
            }
            // Liquid transitions use original occupancy tests. Holding sampled
            // movement parameters across a transition is explicitly approximate.
            bool oldWet=p.wet;
            p.wet=Collision.WetCollision(p.position,p.width,p.height);p.honeyWet=Collision.honey;p.shimmerWet=Collision.shimmer;
            p.lavaWet=p.wet && Collision.LavaCollision(p.position,p.width,p.height);
            if(appliedJumpHeight>0 && oldWet && !p.wet && p.wetSlime==0 && p.jump>appliedJumpHeight/5)p.jump=appliedJumpHeight/5;
            if(p.wetSlime>0)p.wetSlime--;
            if(p.swimTime>0){p.swimTime--;if(!p.wet)p.swimTime=0;}
            if(p.wet || oldWet!=p.wet)Quality|=4;
            bool ignorePlatforms=broom || p.gravDir==-1f,fallThrough=broom || p.controlDown || ignorePlatforms;
            float movement=p.shimmerWet?0.375f:p.honeyWet && !p.ignoreWater?0.25f:p.wet && !p.ignoreWater && !p.merman && !p.trident?0.5f:1f;
            float length=p.velocity.Length(),limit=Math.Min(16f,Math.Min(p.width-0.5f,p.height-0.5f));
            if(!Finite(length) || limit<=0)throw new InvalidDataException("Invalid player movement magnitude.");
            int segments=Math.Max(1,(int)Math.Ceiling(length/limit));if(segments>32)throw new InvalidDataException("Player movement exceeds bounded collision continuation.");
            Vector2 velocity=p.velocity,total=Vector2.Zero;
            for(int part=0;part<segments;part++)
            {
                p.velocity=velocity/segments;
                if(ordinary || hover)
                {
                    p.SlopeDownMovement();
                    if(p.velocity.Y==p.gravity)Collision.StepDown(ref p.position,ref p.velocity,p.width,p.height,ref p.stepSpeed,ref p.gfxOffY,(int)p.gravDir,p.waterWalk || p.waterWalk2);
                    if(p.gravDir==1f && (p.carpetFrame!=-1 || p.velocity.Y>=p.gravity) && !p.controlDown || p.gravDir==-1f && (p.carpetFrame!=-1 || p.velocity.Y<=p.gravity) && !p.controlUp)
                        Collision.StepUp(ref p.position,ref p.velocity,p.width,p.height,ref p.stepSpeed,ref p.gfxOffY,(int)p.gravDir,p.controlUp);
                }
                Vector2 proposed=p.velocity;p.velocity=p.TileCollision(p.position,proposed,fallThrough,ignorePlatforms);
                if(Collision.up && p.gravDir==1f || Collision.down && p.gravDir==-1f)p.jump=0;
                if(p.waterWalk || p.waterWalk2)p.velocity=Collision.WaterCollision(p.position,p.velocity,p.width,p.height,fallThrough,false,p.waterWalk);
                Vector2 displacement=p.velocity*movement;
                if(p.velocity.X!=proposed.X)displacement.X=p.velocity.X;
                if(p.velocity.Y!=proposed.Y)displacement.Y=p.velocity.Y;
                p.position+=displacement;p.SlopingCollision(fallThrough,ignorePlatforms);total+=p.velocity;
                // Once stopped on an axis, later bounded substeps cannot push
                // through the same surface using the original full velocity.
                if(p.velocity.X==0)velocity.X=0;if(p.velocity.Y==0)velocity.Y=0;
            }
            p.velocity=total;
            if(p.gravDir==1f && Collision.up || p.gravDir==-1f && Collision.down)
            {p.velocity.Y=0.01f*p.gravDir;if(!p.merman)p.jump=0;}
            // Player.Update applies the original world border after collision.
            // Without it, even a stationary edge player drifts by one native
            // acceleration step and changes NPC.targetRect's integer branch.
            // Native death/save exits remain fenced by NativeEffectBoundary.
            p.BordersMovement();
            // Original Player.Update clears these phase accumulators after
            // movement; native minions rebuild rank and occupied slots in
            // projectile order. Retaining yesterday's total shifts minionPos
            // every update and can incorrectly kill an over-budget minion.
            ResetMinionCounts(p);
            // Locked broom/bee PlayerFrame branches own flight compensation
            // and the near-ground landing transition. Its UpdateFrame has no
            // idle RNG or light (unlike other mount types); never generalize
            // this call to arbitrary mounts or invoke their UpdateEffects.
            if(hover)
            {
                if(p.velocity.Y!=0 && p.mount.RunningGraceTime<=0)
                {if(p.wet)p.mount.UpdateFrame(p,4,p.velocity);else{p.mount.TryBeginningFlight(p,2);p.mount.UpdateFrame(p,2,p.velocity);p.mount.TryLanding(p);}}
                else p.mount.UpdateFrame(p,p.mount.GetIntendedGroundedFrame(p),p.velocity);
            }
            if(p.position!=old || p.controlLeft || p.controlRight || p.controlJump)Quality|=1;
            if(!Finite(p.position.X) || !Finite(p.position.Y) || !Finite(p.velocity.X) || !Finite(p.velocity.Y))throw new InvalidDataException("Nonfinite player continuation.");
            return profile;
        }
        private static bool AdvanceBuffClocks(Player p,out float speed)
        {
            // Buff clocks belong to Player.Update even when equipment or a
            // complex movement profile prevents speed reconstruction. Keep
            // the time 1 -> 0 effect for this step, then native forward-order
            // DelBuff compaction; unknown effects still retain exact premises.
            speed=1f;bool ordinary=true;
            for(int i=0;i<p.buffType.Length;i++)
            {
                int type=p.buffType[i];if(type<=0)continue;
                ordinary&=type==2 || type==3 || type==26 || type==206 || type==207;
                if(p.buffTime[i]<=0)continue;
                if(type==3)speed+=.25f;else if(type==26)speed+=.2f;else if(type==206)speed+=.3f;else if(type==207)speed+=.4f;
                if(p.whoAmI==Main.myPlayer && OrdinaryClock(type) && !Terraria.ID.BuffID.Sets.TimeLeftDoesNotDecrease[type])p.buffTime[i]--;
            }
            if(p.whoAmI==Main.myPlayer)for(int i=0;i<p.buffType.Length;i++)if(p.buffType[i]>0 && p.buffTime[i]<=0)p.DelBuff(i);
            return ordinary && !Main.dontStarveWorld;
        }
        private static bool OrdinaryClock(int type)
        {
            // Locked .8 UpdateBuffs: exclude renewal/deletion/type-changing
            // branches, pets/mounts, and adjacent environmental refreshes.
            // Remaining clocks use its common decrement; movement/effect
            // changes still require exact observed history, not frozen timers.
            if(type>=Terraria.ID.BuffID.Count)throw new InvalidDataException("Unknown player buff clock.");
            if(Terraria.ID.BuffID.Sets.MountType[type]!=-1 || Main.vanityPet[type] || Main.lightPet[type] || type>=95 && type<=100 || type>=170 && type<=181 || type>=332 && type<=334)return false;
            switch(type)
            {
                // Summon ownership and native legacy pet renewal.
                case 49:case 60:case 64:case 83:case 125:case 126:case 133:case 134:case 135:case 139:case 140:case 161:case 182:case 187:case 188:case 213:case 214:case 216:case 263:case 271:case 322:case 325:case 335:case 355:case 385:case 386:case 389:case 390:case 393:case 394:
                // Conditional removal, random insertion and phase refresh.
                case 28:case 34:case 37:case 38:case 62:case 103:case 148:case 151:case 353:
                // Player.Update scene refresh before UpdateBuffs.
                case 86:case 87:case 89:case 146:case 147:case 157:case 158:case 194:case 215:case 350:return false;
                default:return true;
            }
        }
        private static void AdvanceOrdinarySpeed(Player p,float speed)
        {
            // Fixed native subset with reconstructible equipment inputs. Never
            // divide the sampled speed by a buff multiplier: an expired buff
            // may already be absent at capture while its last-step effect is
            // still in the observed parameters. Frame zero remains untouched;
            // each future step rebuilds from the original base values instead.
            // Other effects retain the existing conditional continuation and
            // strict premise rejection; this is not a full Player.Update.
            if(Player.originalRunSpeed!=3f || p.slowOgreSpit || p.dazed || p.burned || p.slow || p.chilled || p.shieldRaised || p.sticky || p.powerrun || p.slippy || p.slippy2 || p.sandStorm || p.shadowArmor || p.hasMagiluminescence || p.empressBrooch || p.wingsLogic>0 || p.carpetFrame!=-1 || p.jumpBoost || p.frogLegJumpBoost || p.wereWolf || p.moonLordLegs || p.inventory[p.selectedItem].type==3106)return;
            for(int slot=0;slot<10;slot++)
            {
                var item=p.GetEffectiveArmor(slot);if(item.IsAir || !p.IsItemSlotUnlockedAndUsable(slot) || item.expertOnly && !Main.expertMode)continue;
                if(slot<3 || !item.accessory || item.type!=54 && item.type!=2423 || item.prefix!=0 && (item.prefix<73 || item.prefix>76))return;
            }
            p.moveSpeed=speed;p.runAcceleration=.08f;p.runSlowdown=.2f;p.maxRunSpeed=p.accRunSpeed=3f;p.autoJump=false;p.jumpSpeedBoost=0;
            for(int slot=3;slot<10;slot++)
            {
                var item=p.GetEffectiveArmor(slot);if(item.IsAir || !p.IsItemSlotUnlockedAndUsable(slot) || item.expertOnly && !Main.expertMode)continue;
                if(item.prefix>=73 && item.prefix<=76)p.moveSpeed+=item.prefix==73?.01f:item.prefix==74?.02f:item.prefix==75?.03f:.04f;
                if(item.type==54)p.accRunSpeed=6f;
                else if(item.type==2423){p.autoJump=true;p.jumpSpeedBoost+=1.6f;}
            }
            p.runAcceleration*=p.moveSpeed;p.maxRunSpeed*=p.moveSpeed;
        }
        private static float MovementParameters(Player p,float defaultGravity,out int jumpHeight)
        {
            // Native Update recomputes ordinary gravity before movement using
            // the prior liquid state and the current altitude. Sampled gravity
            // cannot be frozen while a player crosses the space boundary.
            float gravity=defaultGravity,fall=p.PortalPhysicsEnabled?35f:10f,jump=5.01f;jumpHeight=15;
            if(p.shimmerWet){gravity=0.15f;jump=5.51f;jumpHeight=23;}
            else if(p.wet)
            {
                if(p.honeyWet){gravity=0.1f;fall=3f;}
                else if(p.merman){gravity=0.3f;fall=7f;}
                else if(p.trident && !p.lavaWet){gravity=p.controlUp?0.1f:0.25f;fall=p.controlUp?2f:6f;jump=5.51f;jumpHeight=25;}
                else{gravity=0.2f;fall=5f;jump=6.01f;jumpHeight=30;}
            }
            if(p.vortexDebuff)gravity=0;
            float size=(float)Main.maxTilesX/4200f;size*=size;
            float altitude=(float)((double)(p.position.Y/16f-(60f+10f*size))/(Main.worldSurface/(Main.remixWorld?1.0:6.0)));
            altitude=Math.Max(Main.remixWorld?0.1f:0.25f,Math.Min(1f,altitude));
            p.gravity=gravity*altitude;p.maxFallSpeed=fall+0.01f;
            if(p.jumpBoost){jump=Math.Max(jump,6.51f);jumpHeight=Math.Max(jumpHeight,20);}if(p.wereWolf){jump+=0.2f;jumpHeight+=2;}if(p.moonLordLegs)jumpHeight++;
            // jumpSpeedBoost already includes the sampled accessory effects.
            jump+=p.jumpSpeedBoost;if(p.sticky){jump/=5f;jumpHeight/=10;}if(p.dazed){jump/=2f;jumpHeight/=5;}
            return jump;
        }
        private static bool Finite(float value){return !float.IsNaN(value)&&!float.IsInfinity(value);}
    }
}
