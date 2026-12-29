using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.Npcs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed class CombatSelection
    {
        private readonly NativeNpcObservation npcs;
        internal readonly WormChains Worms=new WormChains();
        private sealed class Receivers
        {
            private readonly NPC[] ordered=new NPC[NpcPredictionCache.Capacity];
            private readonly float[] distances=new float[NpcPredictionCache.Capacity];
            internal int Count;
            internal NPC At(int index){return index>=0 && index<Count?ordered[index]:null;}
            internal void Clear(){Count=0;Array.Clear(ordered,0,ordered.Length);}
            internal void Add(NPC n,Vector2 center,float radiusSquared)
            {
                var box=ReceiveBounds(n);
                float dx=center.X-MathHelper.Clamp(center.X,box.Left,box.Right),dy=center.Y-MathHelper.Clamp(center.Y,box.Top,box.Bottom),distance=dx*dx+dy*dy;
                if(distance>radiusSquared || Count>=ordered.Length)return;
                int at=Count;
                while(at>0 && (distances[at-1]>distance || distances[at-1]==distance && ordered[at-1].whoAmI>n.whoAmI))
                {ordered[at]=ordered[at-1];distances[at]=distances[at-1];at--;}
                ordered[at]=n;distances[at]=distance;Count++;
            }
        }
        // The regular in-range list still feeds the independent extra route.
        // Only the attack and its single marker use the restricted list.
        private readonly Receivers ordinary=new Receivers(),parts=new Receivers();
        internal int CandidateCount {get{return Locked?parts.Count:ordinary.Count;}}
        internal NPC Candidate(int index){return (Locked?parts:ordinary).At(index);}
        internal int DisplayCount {get{return ordinary.Count;}}
        internal NPC DisplayCandidate(int index){return ordinary.At(index);}
        internal NpcIdentity Target {get;private set;}
        internal Vector2 RealMouse {get;private set;}
        internal bool HasMouse {get;private set;}
        internal bool HasTarget {get;private set;}
        internal bool ClearLine {get;private set;}
        internal CombatSelection(NativeNpcObservation npcs){this.npcs=npcs;}
#if DEBUG
        internal int Candidates {get;private set;}
        internal int LineQueries {get;private set;}
#endif
        internal void SampleMouse(HostInputState input)
        {
            if(!input.SampleFocused || Main.GameViewMatrix==null || Main.LocalPlayer==null)return;
            float zoom=Main.GameViewMatrix.RenderZoom.X;
            if(zoom<=0 || float.IsNaN(zoom) || float.IsInfinity(zoom))return;
            // This is the native input formula, before any combat input lease.
            // PhysicalMapX/Y were read once by HostInputState from MouseInfo.
            var center=PlayerInput.OriginalScreenSize*.5f;
            int x=(int)(center.X+(input.PhysicalMapX-center.X)/zoom),y=(int)(center.Y+(input.PhysicalMapY-center.Y)/zoom);
            RealMouse=Main.screenPosition+new Vector2(x,Main.LocalPlayer.gravDir<0?Main.screenHeight-y:y);HasMouse=true;
        }
        internal static bool ProjectileLike(NPC n){return n.type==372 || n.type==373 || n.type>=0 && n.type<NPCID.Sets.ProjectileNPC.Length && NPCID.Sets.ProjectileNPC[n.type];}
        internal static bool Receives(NPC n,bool dummy)
        {
            if(n==null || !n.active || n.life<=0 || n.dontTakeDamage)return false;
            if(n.type==NPCID.TargetDummy)return dummy;
            // Receiving damage is independent of contact damage and homing.
            // In particular, devotees and the vulnerable ritual clone can be
            // struck while damage==0 and chaseable==false.
            return !n.friendly && !n.immortal;
        }
        // Local protection applies to aim, not an NPC's global damage state.
        // Leave path-only observation independent and let vanilla decide which
        // critters have turned hostile. Consumers recheck after Player.Update
        // has applied the inventory effects for the current hand.
        internal static bool Selectable(NPC n,Player player,ObservationOptions options)
        {return Receives(n,options.Dummy) && (!options.Aim || CanRemainAimTarget(n,player,options));}
        private static bool CanRemainAimTarget(NPC n,Player player,ObservationOptions options)
        {
            // Vanilla checkDead can restore lifeMax and leave the same actor
            // active for the rest of the fight. Read the synchronized terminal
            // phase even before client AI updates dontTakeDamage. Closed eyes
            // and the core's teleport (-2) are temporary, not terminal.
            switch(n.type)
            {
                case NPCID.MoonLordHead:return n.ai[0]!=-2 && n.ai[0]!=-3;
                case NPCID.MoonLordHand:return n.ai[0]!=-2;
                case NPCID.MoonLordCore:return n.ai[0]!=2 && n.ai[0]!=3;
                case NPCID.LunarTowerSolar:case NPCID.LunarTowerVortex:
                case NPCID.LunarTowerNebula:case NPCID.LunarTowerStardust:return n.ai[2]!=1;
                case NPCID.DetonatingBubble:return n.ai[0]!=1;
            }
            // Same exception as the vanilla Guide, even when the player
            // has none. Opting in never overrides an equipped Guide.
            return options.Critters && !player.dontHurtCritters ||
                !NPCID.Sets.CountsAsCritter[n.type] || n.IsCritterThatIsHostileToPlayers();
        }
        internal static Rectangle ReceiveBounds(NPC n)
        {
            var box=new Rectangle((int)(n.position.X+n.netOffset.X),(int)(n.position.Y+n.netOffset.Y),n.width,n.height);
            // The tail extension is available to projectiles; melee keeps the
            // body rectangle. Selection uses the union of legal attack areas.
            if(n.type==414)box.Inflate(8,8);return box;
        }
        internal static NpcIdentity Identity(NPC n,long session){return new NpcIdentity(session,n,n.whoAmI,n.generation,n.type,n.netID);}
        internal static bool Valid(NpcIdentity key,long session)
        {return key.Session==session && Main.npc!=null && key.Slot>=0 && key.Slot<Main.npc.Length && Main.npc[key.Slot]!=null && Main.npc[key.Slot].active && Identity(Main.npc[key.Slot],session).Equals(key);}
        private Player aimPlayer;
        private NpcIdentity locked,selectedHead;
        internal bool Locked {get{return locked.Token!=null;}}
        internal bool WatchingReset {get{return aimPlayer!=null;}}
        private static bool Alive(Player p){return p!=null && p.active && !p.dead && !p.ghost;}
        internal void Clear(){Worms.Clear();RetireTarget();HasMouse=false;ordinary.Clear();parts.Clear();aimPlayer=null;locked=default(NpcIdentity);}
        // The hotkey reads the effective selection synchronously, including a
        // possible last-minute reachability replacement. No search or input
        // intent survives a miss. A body must still belong to its sampled head.
        internal void ToggleLock(long session,ObservationOptions options)
        {
            if(Locked){locked=default(NpcIdentity);return;}
            if(!Alive(aimPlayer) || !ReferenceEquals(aimPlayer,Main.LocalPlayer) || !HasTarget || !Valid(Target,session))return;
            var n=Main.npc[Target.Slot];
            if(!Selectable(n,aimPlayer,options))return;
            if(WormChains.Family(n.type)==0 || WormChains.IsHead(n.type))locked=Target;
            else if(selectedHead.Token!=null && Worms.StillLinked(selectedHead))locked=selectedHead;
        }
        internal void ValidateLock(bool enabled,long session,ObservationOptions options)
        {
            if(!WatchingReset)return;
            // Temporary immunity empties the receive list without retiring
            // the owner. Death phases and local protection retire it instead.
            if(enabled && Alive(aimPlayer) && ReferenceEquals(aimPlayer,Main.LocalPlayer) &&
                (!Locked || Valid(locked,session) && Main.npc[locked.Slot].life>0 && (options.Dummy || locked.Type!=NPCID.TargetDummy) &&
                 CanRemainAimTarget(Main.npc[locked.Slot],aimPlayer,options)))return;
            if(Locked)RetireTarget();
            aimPlayer=null;locked=default(NpcIdentity);
        }
        internal void ObserveReset(NPC npc)
        {
            if(!WatchingReset)return;
            bool owner=ReferenceEquals(locked.Token,npc);
            if(owner || ReferenceEquals(Target.Token,npc) || ReferenceEquals(selectedHead.Token,npc))RetireTarget();
            if(owner)locked=default(NpcIdentity);
        }
        internal bool LockedReceiverCurrent
        {get{return !Locked || Target.Equals(locked) || selectedHead.Equals(locked) && Worms.StillLinked(locked);}}
        internal void Choose(NPC npc,long session,bool reachable)
        {
            if(npc==null){RetireTarget();return;}
            HasTarget=true;Target=Identity(npc,session);ClearLine=reachable;
            var head=WatchingReset?Worms.Head(npc):null;
            selectedHead=head==null?default(NpcIdentity):Identity(head,session);
        }
        internal void RetireTarget(){HasTarget=ClearLine=false;Target=selectedHead=default(NpcIdentity);}
        internal void Update(ObservationOptions options,long session,bool select,CombatGeometry geometry)
        {
            var player=Main.LocalPlayer;RetireTarget();ordinary.Count=parts.Count=0;Worms.Begin(session);
            bool watch=select && options.Aim && options.AimLock;
            ValidateLock(watch,session,options);
            if(!Alive(player))return;
            aimPlayer=watch?player:null;
            Vector2 center=options.MouseCenter?RealMouse:player.Center;
            bool canSelect=select && (!Locked || options.Path) && (!options.MouseCenter || HasMouse);
            float radius=!canSelect?0:options.MouseCenter?options.Radius*16:PlayerRadius(player.Center);
            // When presentation needs no list, the pinned root alone can
            // seed the chain index. Other NPCs cannot enter this selection.
            bool scan=canSelect || geometry!=null || !Locked;
            if(!scan && WormChains.IsHead(locked.Type))Worms.ObserveHead(Main.npc[locked.Slot]);
            for(int i=0;scan && i<npcs.Count;i++)
            {
                var n=npcs.Active(i);if(n==null)continue;
                geometry?.Npc(n);
                if(select && WormChains.IsHead(n.type))Worms.ObserveHead(n);
                if(!canSelect || !Selectable(n,player,options))continue;
#if DEBUG
                Candidates++;
#endif
                ordinary.Add(n,center,radius*radius);
            }
            if(Locked)
            {
                // No camera/radius cut. Only walk the verified chain of this
                // exact head; a new head after a split owns its own receivers.
                var root=Main.npc[locked.Slot];
                if(Receives(root,options.Dummy))parts.Add(root,player.Center,float.PositiveInfinity);
                if(WormChains.IsHead(root.type))
                    for(var n=Worms.Next(root,root);n!=null;n=Worms.Next(root,n))
                        if(Receives(n,options.Dummy))parts.Add(n,player.Center,float.PositiveInfinity);
            }
            // Rank only inside the chosen list. The lock allows the ordinary
            // same-chain reachability proof but no cross-target replacement.
            // Actual input consumers still verify permission independently.
            if(CandidateCount>0)Choose(Candidate(0),session,false);
        }
        internal static float PlayerRadius(Vector2 center)
        {
            if(Main.GameViewMatrix==null || Main.LocalPlayer==null || Main.screenWidth<=0 || Main.screenHeight<=0 ||
                !Finite(center.X) || !Finite(center.Y) || !Finite(Main.screenPosition.X) || !Finite(Main.screenPosition.Y))return 800;
            var inverse=Matrix.Invert(Main.GameViewMatrix.ZoomMatrix);double farSquared=0;
            for(int i=0;i<4;i++)
            {
                var p=Vector2.Transform(new Vector2((i&1)==0?0:Main.screenWidth,(i&2)==0?0:Main.screenHeight),inverse);
                if(!Finite(p.X) || !Finite(p.Y))return 800;
                if(Main.LocalPlayer.gravDir<0)p.Y=Main.screenHeight-p.Y;
                double dx=(double)p.X+Main.screenPosition.X-center.X,dy=(double)p.Y+Main.screenPosition.Y-center.Y;
                farSquared=Math.Max(farSquared,dx*dx+dy*dy);
            }
            // The final camera, including an OFF-retained wide view, owns this
            // candidate circle. Keep its ten-tile padding and nearest-hitbox
            // ordering; visibility never grants weapon or interaction reach.
            double radius=Math.Max(50,Math.Ceiling(Math.Sqrt(farSquared)/16)+10)*16;
            // Reject invalid/degenerate geometry before Update squares radius.
            // No fixed tile ceiling may discard a valid visible receiver.
            return double.IsNaN(radius) || double.IsInfinity(radius) || radius>=Math.Sqrt(float.MaxValue)?800:(float)radius;
        }
        private static bool Finite(float value){return !float.IsNaN(value) && !float.IsInfinity(value);}
    }
}
