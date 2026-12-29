using System;
using System.Collections.Generic;
using JueMingR.Platform.Combat;
using Terraria;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class NpcPredictionSource
    {
        // A critter checks damage > 0, even for an untargetable enemy.
        // Fairies repel other fairies instead. Keep the native slot order
        // and snapshot just their scalar motion, never another AI or world.
        private IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> flightCensus;
        internal IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> FlightCensus=>flightCensus;

        // The caller excludes its own actor. A newly hostile or transformed
        // peer matters even when it had no row at publication time.
        internal static bool IsFlightNeighbor(int actorStyle,NPC peer)
        {
            return peer!=null && peer.active &&
                (actorStyle==112?peer.aiStyle==112:peer.damage>0 && !peer.friendly);
        }

        private bool FlightDependsOn(int slot)
        {
            if(flightCensus==null)return false;
            for(int i=0;i<flightCensus.Count;i++)if(flightCensus[i].Id.Slot==slot)return true;
            return false;
        }

        private void CaptureFlyingCritters(NPC actor,long session,ref PredictionEnvironment env)
        {
            if(actor.type==661 && actor.target>=0 && actor.target<Main.maxPlayers)
                env.FlightTargetHallow=Main.player[actor.target]?.ZoneHallow==true;
            env.FlightNeighbors=flightCensus=ReadFlightCensus(actor,session,flightCensus);
        }

        internal static IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> ReadFlightCensus(
            NPC actor,long session,IReadOnlyList<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> previous=null)
        {
            List<(NpcIdentity Id,MotionRect Area,float Vx,float Vy)> contacts=null;
            int count=0;
            for(int slot=0;slot<Main.maxNPCs;slot++)
            {
                var n=Main.npc[slot];
                if(n==actor || !IsFlightNeighbor(actor.aiStyle,n))continue;
                var id=CombatSelection.Identity(n,session);
                var area=new MotionRect(n.position.X,n.position.Y,n.width,n.height);
                // Prefix and tail may ask again in the same update. Recheck
                // every raw read, only copy when an actual value differs.
                if(contacts==null)
                {
                    if(previous!=null && count<previous.Count)
                    {
                        var old=previous[count];
                        if(id.Equals(old.Id) && PredictionPlayers.Same(old.Area,area) && n.velocity.X==old.Vx && n.velocity.Y==old.Vy)
                        {count++;continue;}
                    }
                    contacts=new List<(NpcIdentity,MotionRect,float,float)>(Math.Max(4,count+1));
                    for(int i=0;i<count;i++)contacts.Add(previous[i]);
                }
                contacts.Add((id,area,n.velocity.X,n.velocity.Y));count++;
            }
            if(count==0)return Array.Empty<(NpcIdentity,MotionRect,float,float)>();
            if(contacts!=null)return contacts.AsReadOnly();
            if(count==previous.Count)return previous;
            var shorter=new (NpcIdentity,MotionRect,float,float)[count];
            for(int i=0;i<count;i++)shorter[i]=previous[i];
            return Array.AsReadOnly(shorter);
        }
    }
}
