using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    // One synchronous selection sample, shared by sight and attack. Collect
    // heads during the existing scan. Only a worm consumer walks the links.
    internal sealed class WormChains
    {
        private const int Capacity=NpcPredictionCache.Capacity;
        private struct Member
        {
            internal NpcIdentity Identity;
            internal int Previous,Next,Owner,Head;
            internal long Sample;
        }
        private readonly NPC[] heads=new NPC[Capacity];
        private readonly Member[] members=new Member[Capacity];
        private readonly int[] versions=new int[Capacity];
        private readonly bool[] complete=new bool[Capacity];
        private long session,sample;
        private int count,revision;
        private bool indexed;
#if DEBUG
        internal int Inspections {get;private set;}
#endif
        internal static int Family(int type)
        {return type>=412 && type<=414?14:Prediction.SegmentedNpcPrediction.Family(type);}
        internal static bool IsHead(int type)
        {
            switch(type)
            {
                case NPCID.TheDestroyer:case NPCID.EaterofWorldsHead:case NPCID.WyvernHead:
                case NPCID.SeekerHead:case NPCID.DevourerHead:case NPCID.GiantWormHead:
                case NPCID.BoneSerpentHead:case NPCID.DiggerHead:case NPCID.LeechHead:
                case NPCID.DuneSplicerHead:case NPCID.TombCrawlerHead:case NPCID.CultistDragonHead:
                case NPCID.BloodEelHead:case 412:return true;
                default:return false;
            }
        }
        private static bool IsTail(int type)
        {
            switch(type)
            {
                case NPCID.TheDestroyerTail:case NPCID.EaterofWorldsTail:case NPCID.WyvernTail:
                case NPCID.SeekerTail:case NPCID.DevourerTail:case NPCID.GiantWormTail:
                case NPCID.BoneSerpentTail:case NPCID.DiggerTail:case NPCID.LeechTail:
                case NPCID.DuneSplicerTail:case NPCID.TombCrawlerTail:case NPCID.CultistDragonTail:
                case NPCID.BloodEelTail:case 414:return true;
                default:return false;
            }
        }
        internal void Begin(long world)
        {session=world;sample++;indexed=false;if(count>0)Array.Clear(heads,0,count);count=0;}
        internal void Clear()
        {Begin(0);Array.Clear(members,0,Capacity);Array.Clear(complete,0,Capacity);}
        internal void ObserveHead(NPC head)
        {if(count<Capacity && Live(head))heads[count++]=head;}
        private static bool Live(NPC part)
        {return part!=null && part.active && part.life>0 && part.whoAmI>=0 && part.whoAmI<Capacity && part.whoAmI<Main.npc.Length && ReferenceEquals(Main.npc[part.whoAmI],part);}
        internal NPC Head(NPC part)
        {
            if(!Live(part) || Family(part.type)==0)return null;
            // A live head is a display target even while invulnerable or while
            // networked children are incomplete. Bodies need a complete chain.
            if(IsHead(part.type))return part;
            Index();
            var member=members[part.whoAmI];
            if(member.Sample!=sample || !complete[member.Head] || !member.Identity.Equals(CombatSelection.Identity(part,session)))return null;
            return CombatSelection.Valid(members[member.Head].Identity,session)?Main.npc[member.Head]:null;
        }
        // Enumerate only a complete, acyclic chain. Never follow an unchecked
        // native link into a new head, a reused slot or another worm.
        internal NPC Next(NPC head,NPC part)
        {
            Index();
            var member=members[part.whoAmI];
            return member.Sample==sample && member.Head==head.whoAmI && complete[member.Head] && member.Next>0
                ?Main.npc[member.Next]:null;
        }
        // Lock acquisition and actual input need a second read. Enumeration
        // and ranking share the same linear, per-sample index.
        internal bool StillLinked(NpcIdentity head)
        {
            int slot=head.Slot;
            if(!CombatSelection.Valid(head,session) || !complete[slot])return false;
            for(int i=0;i<Capacity;i++)
            {
                var member=members[slot];
                if(member.Sample!=sample || member.Head!=head.Slot || !CombatSelection.Valid(member.Identity,session))return false;
                var n=Main.npc[slot];
                if(n.life<=0 || n.ai[0]!=member.Next || n.ai[1]!=member.Previous || n.realLife!=member.Owner ||
                    Family(n.type)!=2 && n.ai[3]!=head.Slot)return false;
                if(IsTail(n.type))return true;
                slot=member.Next;
            }
            return false;
        }
        internal int Version(NPC head)
        {Index();return Live(head) && members[head.whoAmI].Sample==sample?versions[head.whoAmI]:0;}
        private void Index()
        {
            if(indexed)return;
            indexed=true;
            for(int i=0;i<count;i++)IndexChain(heads[i]);
        }
        private void IndexChain(NPC head)
        {
            int root=head.whoAmI,family=Family(head.type);
            bool valid=false,changed=false;
            NPC part=head;
            for(int i=0;i<Capacity;i++)
            {
#if DEBUG
                Inspections++;
#endif
                int slot=part.whoAmI;
                var old=members[slot];
                if(old.Sample==sample)break;
                var identity=CombatSelection.Identity(part,session);
                changed|=old.Sample!=sample-1 || !old.Identity.Equals(identity) || old.Head!=root ||
                    old.Next!=part.ai[0] || old.Previous!=part.ai[1] || old.Owner!=part.realLife;
                members[slot]=new Member{Sample=sample,Identity=identity,Head=root,Previous=(int)part.ai[1],Next=(int)part.ai[0],Owner=part.realLife};
                // AI_006 deliberately clears realLife on Eater segments. All
                // other families write the head slot to ai[3] and realLife.
                if(family==2?part.realLife!=-1:part.realLife!=root || part.ai[3]!=root)break;
                if(i==0 && part.ai[1]!=0)break;
                if(IsTail(part.type)){valid=part.ai[0]==0;break;}
                float next=part.ai[0];
                if(!(next>0 && next<Capacity && next<Main.npc.Length) || next!=(int)next)break;
                var child=Main.npc[(int)next];
                if(!Live(child) || child.whoAmI!=next || Family(child.type)!=family || IsHead(child.type) || child.ai[1]!=slot)break;
                part=child;
            }
            if(changed || complete[root]!=valid)versions[root]=++revision;
            complete[root]=valid;
        }
    }
}
