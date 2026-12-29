using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using JueMingR.TerrariaHost.Npcs;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    // Mirrors 1.4.6.2 BigProgressBarSystem without calling TryTracking, which
    // owns mutable UI state. Search range admits a new encounter, never drops
    // an already tracked identity. Membership and motion are separate: e.g.
    // twins share health presentation but require independent trajectories.
    internal sealed class CombatBossRoster
    {
        private const int Capacity=NpcPredictionCache.Capacity;
        private readonly NpcIdentity[] tracked=new NpcIdentity[Capacity];
        internal readonly bool[] Excluded=new bool[Capacity];
        internal readonly NPC[] Targets=new NPC[Capacity];
        // The existing roster visits even unselectable and offscreen actors.
        // Keep just the damaging slots for this update. A cold butterfly
        // without a forecast may need an immediate avoidance check.
        private readonly int[] threats=new int[Capacity];
        private int threatCount;
        internal bool ClearForPulse(NPC actor,int steps)
        {
            var center=actor.Center;
            for(int i=0;i<threatCount;i++)
            {
                var n=Main.npc[threats[i]];
                if(n==actor)continue;
                if(Math.Abs(n.Center.X-center.X)<=n.width*.5f+134+steps*Math.Abs(n.velocity.X) &&
                    Math.Abs(n.Center.Y-center.Y)<=n.height*.5f+134+steps*Math.Abs(n.velocity.Y))return false;
            }
            return true;
        }
        internal int Count {get;private set;}
        internal bool HasExtra {get;private set;}

        internal void Clear()
        {
            Array.Clear(tracked,0,Capacity);
            Array.Clear(Targets,0,Count);
            Count=threatCount=0;HasExtra=false;
        }
        private static bool Eligible(NPC n)
        {
            if(n.life<=0 || n.type<0 || n.type>=NPCID.Sets.BossHeadTextures.Length)return false;
            switch(n.netID)
            {
                case 68:case 249:case 440:case 548:case 549:return false;
                case 125:case 126:case 13:case 14:case 15:case 266:case 245:case 246:return true;
                case 396:case 397:case 398:
                    return n.ai[0]!=-2 && n.ai[0]!=-3 &&
                        (n.type!=398 || n.ai[0]!=2 && n.ai[0]!=-1 && n.localAI[3]!=0);
                case 491:case 395:return true;
                case 393:case 394:case 492:return false; // resolved through the actual parent below
                case 517:case 422:case 507:case 493:
                    var p=Main.LocalPlayer;
                    bool zone=n.netID==517?p.ZoneTowerSolar:n.netID==422?p.ZoneTowerVortex:n.netID==507?p.ZoneTowerNebula:p.ZoneTowerStardust;
                    if(!zone || n.ai[2]==1)return false;
                    break;
                case 668:if(!NPC.IsDeerclopsHostile())return false;break;
            }
            return n.GetBossHeadTextureIndex()!=-1;
        }

        private static NPC Parent(float slot,int type)
        {
            int i=(int)slot;
            if(slot!=i || i<0 || i>=Main.npc.Length || i>=Capacity)return null;
            var n=Main.npc[i];
            return n!=null && n.active && n.type==type && n.life>0?n:null;
        }
        private void Include(NPC n,long session)
        {
            tracked[n.whoAmI]=CombatSelection.Identity(n,session);
            if(Excluded[n.whoAmI])return;
            Excluded[n.whoAmI]=true;
            Targets[Count++]=n;
        }
        private bool Part(NPC n,bool brain,bool wall,bool plant,bool golem,bool moon,bool eater)
        {
            if(Excluded[n.whoAmI])return true;
            NPC parent=null;
            switch(n.type)
            {
                case 14:case 15:return eater;
                case 36:parent=Parent(n.ai[1],35);break;
                case 128:case 129:case 130:case 131:parent=Parent(n.ai[1],127);break;
                case 392:case 393:case 394:parent=Parent(n.ai[0],395);break;
                case 492:parent=Parent(n.ai[0],491);break;
                case 267:return brain; // creepers contribute to the Brain bar
                case 114:case 115:return wall;
                case 263:case 264:return plant;
                case 245:case 246:case 247:case 248:case 249:return golem;
                case 396:case 397:case 398:return moon;
            }
            return parent!=null && Excluded[parent.whoAmI];
        }

        internal void Collect(NativeNpcObservation npcs,CombatSelection selection,long session)
        {
            Array.Clear(Excluded,0,Capacity);
            Array.Clear(Targets,0,Count);
            Count=threatCount=0;HasExtra=false;
            var search=new Rectangle((int)Main.screenPosition.X,(int)Main.screenPosition.Y,Main.screenWidth,Main.screenHeight);
            search.Inflate(5000,5000);
            bool eater=false,twins=false,brain=false,wall=false,plant=false;
            NPC golem=null,moon=null;
            for(int i=0;i<npcs.Count;i++)
            {
                var n=npcs.Active(i);
                if(NpcPredictionSource.IsFlightNeighbor(65,n))threats[threatCount++]=i;
                bool retained=n!=null && tracked[i].Equals(CombatSelection.Identity(n,session));
                tracked[i]=default(NpcIdentity);
                if(n==null || n.whoAmI!=i || !retained && !search.Intersects(n.Hitbox))continue;
                if(n.netID==393 || n.netID==394 || n.netID==492)
                {
                    var owner=Parent(n.ai[0],n.netID==492?491:395);
                    if(owner!=null && Eligible(owner))Include(owner,session);
                    continue;
                }
                if(!Eligible(n))continue;
                switch(n.netID)
                {
                    case 13:case 14:case 15:eater=true;continue;
                    case 125:case 126:twins=true;continue;
                    case 245:case 246:if(golem==null || n.type==245)golem=n;continue;
                    case 396:case 397:case 398:if(moon==null || n.type==398 || n.type==396 && moon.type==397)moon=n;continue;
                    case 266:brain=true;break;
                    case 113:wall=true;break;
                    case 262:plant=true;break;
                }
                Include(n,session);
            }
            if(golem!=null)Include(golem,session);
            if(moon!=null)Include(moon,session);
            // A local Eater fragment admits every live head, even when a
            // severed link cannot identify a body. Never deduce a link from
            // distance. The same shared-bar rule admits the other twin.
            if(eater || twins)
            for(int i=0;i<npcs.Count;i++)
            {
                var n=npcs.Active(i);
                if(n!=null && n.whoAmI==i && n.life>0 && (eater && n.type==13 || twins && (n.type==125 || n.type==126)))Include(n,session);
            }
            if(Count==0)return;
            // A later same-worm reachability probe may select any pinned
            // segment, including one outside the ordinary display radius.
            int pinned=selection.Locked?selection.CandidateCount:0;
            for(int i=0;i<selection.DisplayCount+pinned;i++)
            {
                var n=i<pinned?selection.Candidate(i):selection.DisplayCandidate(i-pinned);
                if(Part(n,brain,wall,plant,golem!=null,moon!=null,eater))Excluded[n.whoAmI]=true;
                else if(WormChains.Family(n.type)!=0 && !WormChains.IsHead(n.type))
                {
                    var head=selection.Worms.Head(n);
                    Excluded[n.whoAmI]=head==null || Excluded[head.whoAmI];
                }
                if(i>=pinned && !Excluded[n.whoAmI])HasExtra=true;
            }
        }
    }
}
