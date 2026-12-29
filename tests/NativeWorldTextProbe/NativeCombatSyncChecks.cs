using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatSyncChecks
    {
        internal static void Run(object context)
        {
            var host=Get(context,"CombatObservation");var source=Get(host,"Prediction");var cache=(NpcPredictionCache)Get(source,"Cache");foreach(var n in Main.npc)n.active=false;
            int previousNetMode=Main.netMode;var previousSections=Main.sectionManager;
            try
            {

            // The isolated harness supplied every tile in its fixed world.
            // This client packet oracle starts from received terrain, so give
            // that world the original section owner's loaded qualification.
            Main.netMode=1;Main.sectionManager=new WorldSections(Netplay.GetSectionX(Main.maxTilesX-1)+1,Netplay.GetSectionY(Main.maxTilesY-1)+1);Main.sectionManager.SetAllSectionsLoaded();
            Main.LocalPlayer.position=new Vector2(600,700);Main.dayTime=false;
            for(int i=0;i<Main.maxPlayers;i++)if(Main.player[i]==null)Main.player[i]=new Player{whoAmI=i};
            var target=(NPC)typeof(NPC).GetMethod("NewNPCInstanceInSlot",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{2,(byte)7});target.SetDefaults(2);target.whoAmI=2;target.active=true;target.target=Main.myPlayer;target.position=new Vector2(800,900);target.velocity=new Vector2(1,0);target.spawnNeedsSyncing=false;
            NativeCombatObservationChecks.Save(host,new ObservationOptions(path:true));var initialIdentity=ActualSyncIdentity(host,2);
            NativeCombatObservationChecks.Fresh(context,host);
            var selection=Get(host,"Selection");
            Console.WriteLine("SYNC PREREQUISITES path="+Get(host,"Path")+" settingsReady="+Get(Get(host,"Settings"),"Ready")+" required="+cache.Required+" hasTarget="+Get(selection,"HasTarget")+" netMode="+Main.netMode+" sections="+(Main.sectionManager!=null)+" playerTileLoaded="+(Main.sectionManager!=null && Main.sectionManager.TileLoaded((int)Main.LocalPlayer.Center.X/16,(int)Main.LocalPlayer.Center.Y/16))+" targetTileLoaded="+(Main.sectionManager!=null && Main.sectionManager.TileLoaded((int)target.Center.X/16,(int)target.Center.Y/16)));
            // Inspect stored values only: Read rejects absent demand/result or
            // a prefix that cannot satisfy this reader's unchanged minimum.
            var demands=GetOptional(cache,"demands") as int[];var minimums=GetOptional(cache,"minimums") as int[];
            var raw=GetOptional(cache,"result") as JueMingR.Platform.Combat.NpcTrajectory;var outcomeIdentity=GetOptional(source,"outcomeIdentity");var work=GetOptional(host,"PredictionWork") as CombatPredictionWork;
            Console.WriteLine("SYNC SOURCE FACTS demand0="+(demands!=null && demands.Length>0?demands[0]:-1)+" minimum0="+(minimums!=null && minimums.Length>0?minimums[0]:-1)+" raw="+(raw!=null)+" rawCount="+(raw==null?-1:raw.Count)+" rawStop="+(raw==null?"none":raw.Stop.ToString())+" rawSample="+(raw==null?-1:raw.SampleTick)+" guc="+Main.GameUpdateCount+" outcomeTick="+(GetOptional(source,"outcomeTick")??"absent")+" outcomeStop="+(GetOptional(source,"outcomeStop")??"absent")+" outcomeLayer="+(GetOptional(source,"outcomeLayer")??"absent")+" outcomeFuture="+(GetOptional(source,"outcomeFuture")??"absent")+" identityMatch="+(outcomeIdentity!=null && outcomeIdentity.Equals(Get(selection,"Target")))+" native="+(GetOptional(source,"Native")!=null)+" work="+(work!=null)+" budgetMs="+(work==null?-1:work.UsedMilliseconds)+" exceeded="+(work!=null && work.Exceeded));
            // Packet assertions need a real publication, not a cold single-GUC
            // latency promise. Retain the first miss above, then let the real
            // Host schedule bounded new updates without changing its budget.
            WaitForPublication(context,host,source,cache,initialIdentity,"initial-publication");
            Require(cache.Read(0)!=null,"Real Host starts a published path before native packet.");
            var before=target.position;target.position.X+=600;var packet=CombatNetworkFixture.Serialize(23,2);target.position=before;
            Require(packet[3]==2 && packet[4]==7,"Original serializer has separate byte slot/generation.");CombatNetworkFixture.Receive(packet);
            Console.WriteLine("SYNC23 native="+target.position+" generation="+target.generation+" cached="+(cache.Read(0)!=null));
            Require(target.position.X==1400 && cache.Read(0)==null,"Actual nonzero-generation packet large correction retires old published geometry.");
            foreach(int type in new[]{2,14})
            {
                // A body without a head is intentionally absent from display.
                // Keep the old packet oracle on an independent, real selected-
                // part consumer, including the same post-packet sampling clock.
                int reader=type==14?2:0;
                if(type==14)cache.Demand(reader,1,30);
                void FreshSample()
                {
                    NativeCombatObservationChecks.Fresh(context,host);
                    if(type!=14)return;
                    if(Main.npc[2].type==14)Require((int)Get(Get(host,"Routes"),"Count")==0,"an orphan segment cannot publish a head line");
                    PrepareSourceComponent(host,source,Main.npc[2]);
                }
                target=(NPC)typeof(NPC).GetMethod("NewNPCInstanceInSlot",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{2,(byte)7});
                target.SetDefaults(type);target.active=true;target.target=Main.myPlayer;target.position=new Vector2(800,900);target.velocity=new Vector2(1,0);target.spawnNeedsSyncing=false;
                FreshSample();target.position.X++;FreshSample();
                var published=cache.Read(reader);Require(published!=null,"Established ordinary/segment history type="+type);
                long epoch=(long)Get(source,"epoch"),prior=(long)Get(Get(source,"rolling"),"priorTick"),relation=(long)Get(Get(source,"segmented"),"relationVersion");
                var token=target;before=target.position;target.position.X+=2;target.velocity.X=2;packet=CombatNetworkFixture.Serialize(23,2);target.position=before;target.velocity.X=1;CombatNetworkFixture.Receive(packet);
                Require(ReferenceEquals(Main.npc[2],token) && target.generation==7 && target.type==type && cache.Read(reader)==null,"Ordinary sync revokes published geometry without replacing identity.");
                Require((long)Get(source,"epoch")>epoch && (long)Get(Get(source,"rolling"),"priorTick")==prior && (long)Get(Get(source,"segmented"),"relationVersion")==relation,"Normal packet retires publication epoch while preserving rolling and segment relation history.");
                FreshSample();var next=cache.Read(reader);Require(next!=null && (type!=14 || next.Quality==JueMingR.Platform.Combat.PredictionQuality.ObservedTrend),"Next completed sample retains measured segmented trend after normal sync.");
                target.position.X+=600;packet=CombatNetworkFixture.Serialize(23,2);target.position.X-=600;CombatNetworkFixture.Receive(packet);Require(cache.Read(reader)==null && (long)Get(source,"epoch")>epoch || type==14 && cache.Read(reader)==null && (long)Get(Get(source,"segmented"),"relationVersion")>relation,"Same-identity large correction retires history separately.");
                var correctionIdentity=ActualSyncIdentity(host,2);
                FreshSample();
                if(type!=14)WaitForPublication(context,host,source,cache,correctionIdentity,"large-correction type="+type);
                Require(cache.Read(reader)!=null,"Large correction can resample real current target.");
                Console.WriteLine("SYNC23 ordinary/correction type="+type+" tokenSame="+ReferenceEquals(Main.npc[2],token));
                foreach(int change in new[]{0,1,2})
                {
                    token=Main.npc[2];FreshSample();var oldIdentity=cache.Read(reader).Identity;
                    byte[] changed;
                    if(change==0){token.spawnNeedsSyncing=true;changed=CombatNetworkFixture.Serialize(23,2);token.spawnNeedsSyncing=false;}
                    else if(change==1){changed=CombatNetworkFixture.Serialize(23,2);changed[4]=(byte)(token.generation+1);}
                    else{int oldNet=token.netID;token.netID=type==14?13:6;changed=CombatNetworkFixture.Serialize(23,2);token.netID=oldNet;}
                    CombatNetworkFixture.Receive(changed);
                    Require(cache.Read(reader)==null && (change==2?ReferenceEquals(Main.npc[2],token):!ReferenceEquals(Main.npc[2],token)),"Real forced instance / generation / same-token netID transformation retires cached identity: "+change);
                    Require(!oldIdentity.Equals(new JueMingR.Platform.Combat.NpcIdentity(oldIdentity.Session,Main.npc[2],2,Main.npc[2].generation,Main.npc[2].type,Main.npc[2].netID)),"Changed identity cannot continue old target.");
                    var changedIdentity=ActualSyncIdentity(host,2);
                    FreshSample();
                    if(type!=14)WaitForPublication(context,host,source,cache,changedIdentity,"changed-target type="+type+" change="+change);
                    Require(cache.Read(reader)!=null,"Reacquire actual changed target.");
                }
                if(type==14)cache.Release(reader);
            }
            SegmentedBoundaries(context,host,source,cache);
            MultiRoutePackets(context,host,cache);
            NativeCombatObservationChecks.Save(host,new ObservationOptions());
            Console.WriteLine("PASS SYNC23 real original serialization/dispatch: nonzero generation, ordinary history, forced instance, generation, same-token transform and large correction.");
            }
            finally{Main.sectionManager=previousSections;Main.netMode=previousNetMode;}
        }
        private static void MultiRoutePackets(object context,object host,NpcPredictionCache cache)
        {
            foreach(var n in Main.npc)n.active=false;
            var routes=Get(host,"Routes");
            NPC Spawn(int slot,int type)
            {
                var n=Main.npc[slot];n.SetDefaults(type);n.whoAmI=slot;n.active=true;n.target=Main.myPlayer;n.spawnNeedsSyncing=false;
                n.position=new Vector2(650+slot*40,620);n.velocity=new Vector2(2,-2);return n;
            }
            var create=typeof(NPC).GetMethod("NewNPCInstanceInSlot",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            for(int id=4;id<=5;id++)create.Invoke(null,new object[]{id,(byte)(id+1)});
            var left=Spawn(4,125);Spawn(5,126);
            Require(left.generation==5 && Main.npc[5].generation==6,"multi-route client instances have explicit nonzero generations");
            NpcTrajectory Find(int slot)
            {
                for(int j=0;j<(int)Get(routes,"Count");j++)
                {
                    var path=(NpcTrajectory)Get(Call(routes,"Read",j),"Path");
                    if(path.Identity.Slot==slot && (bool)Call(routes,"Published",path))return path;
                }
                return null;
            }
            void Recover()
            {
                for(int i=0;i<16 && (Find(4)==null || Find(5)==null);i++)NativeCombatObservationChecks.Fresh(context,host);
                Require(Find(4)!=null && Find(5)!=null && cache.Required==0,"both bosses published without any aim or selected-cache demand");
            }
            Recover();
            foreach(string change in new[]{"velocity","reset","slot"})
            {
                var first=Find(4);var other=Find(5);
                if(change=="reset")Spawn(4,125);
                else
                {
                    var before=left.velocity;float oldPhase=left.ai[2];
                    left.velocity.X+=3;left.ai[2]+=12;left.spawnNeedsSyncing=change=="slot";
                    var packet=CombatNetworkFixture.Serialize(23,4);
                    left.velocity=before;left.ai[2]=oldPhase;left.spawnNeedsSyncing=false;
                    CombatNetworkFixture.Receive(packet);
                    Require(Main.npc[4].velocity.X==before.X+3 && Main.npc[4].ai[2]==oldPhase+12,"real AI and velocity correction applied");
                }
                Require(Find(4)==null && ReferenceEquals(other,Find(5)),"before next update, retire only the changed display "+change);
                Require(ReferenceEquals(Main.npc[4],left)==(change!="slot"),"native instance replacement matches "+change);
                left=Main.npc[4];Recover();
                Require(!ReferenceEquals(first,Find(4)) && Find(4).SampleTick==Main.GameUpdateCount,"new sample recovers corrected display "+change);
            }
            Call(host,"ObservePlayerRelocation",Main.LocalPlayer);
            Require(Find(4)==null && Find(5)==null,"relocation retires both player-dependent routes immediately");
            Recover();
            Console.WriteLine("PASS SYNC23 dual path only, corrected AI and velocity, same-object reset, replaced slot, relocation and independent readmission.");
        }
        private static NpcIdentity ActualSyncIdentity(object host,int slot)
        {
            var npc=Main.npc[slot];
            return new NpcIdentity((long)Get(host,"Session"),npc,slot,npc==null?-1:npc.generation,npc==null?-1:npc.type,npc==null?-1:npc.netID);
        }
        private static void WaitForPublication(object context,object host,object source,NpcPredictionCache cache,NpcIdentity expected,string stage)
        {
            // Only initial publication and the two generic reacquisition
            // premises may span real updates. A hard or optional pause can
            // happen before Outcome exists; its incidental scalar shape must
            // not define readiness. Public failure and a current Source failure
            // end the wait. Normal-sync history and same-GUC checks never wait.
            int limit=(int)Get(host,"DisplayRefreshUpdates")*3,advanced=0;
            while(PublicationPending(host,source,cache,expected,stage,advanced,limit))
            {
                if(advanced>=limit)break;
                NativeCombatObservationChecks.Fresh(context,host);advanced++;
            }
        }
        private static bool PublicationPending(object host,object source,NpcPredictionCache cache,NpcIdentity expected,string stage,int advanced,int limit)
        {
            var selection=Get(host,"Selection");var selected=(NpcIdentity)Get(selection,"Target");
            var path=cache.Read(0);var raw=GetOptional(cache,"result") as NpcTrajectory;var budget=GetOptional(host,"PredictionWork") as CombatPredictionWork;
            var demands=GetOptional(cache,"demands") as int[];var minimums=GetOptional(cache,"minimums") as int[];
            long now=Main.GameUpdateCount,fullTick=(long)Get(host,"optionalTick"),shortTick=(long)Get(host,"displayShortTick"),outcomeAt=(long)Get(source,"outcomeTick");
            bool hasTarget=(bool)Get(selection,"HasTarget"),selectedMatches=hasTarget && selected.Equals(expected);
            bool liveMatches=Main.npc[expected.Slot]!=null && Main.npc[expected.Slot].active && expected.Equals(ActualSyncIdentity(host,expected.Slot));
            bool optionalTargetMatches=expected.Equals((NpcIdentity)Get(host,"optionalTarget"));var outcomeIdentity=GetOptional(source,"outcomeIdentity");
            bool optional=(bool)Get(host,"OptionalPreparation"),pathEnabled=(bool)Get(host,"Path"),sourceAvailable=(bool)Get(host,"PredictionAvailable"),selectionAvailable=(bool)Get(host,"SelectionAvailable"),targetFailed=(bool)Get(host,"TargetPredictionFailed");
            int demand=demands!=null && demands.Length>0?demands[0]:0,minimum=minimums!=null && minimums.Length>0?minimums[0]:0;
            bool exceeded=budget!=null && budget.Exceeded;
            bool sourceFailure=path==null && outcomeAt==now && !object.Equals(Get(source,"outcomeLayer"),PredictionFailureLayer.None);
            bool pending=path==null && pathEnabled && sourceAvailable && selectionAvailable && !targetFailed && demand>0 && minimum>0 && minimum<=demand && liveMatches && selectedMatches && !sourceFailure;
            Console.WriteLine("SYNC PUBLICATION stage="+stage+" advanced="+advanced+" limit="+limit+" guc="+now+" hasTarget="+hasTarget+" selectedMatches="+selectedMatches+" liveMatches="+liveMatches+" expected="+expected.Slot+"/"+expected.Generation+"/"+expected.Type+" path="+(path!=null)+" rawCount="+(raw==null?-1:raw.Count)+" rawStop="+(raw==null?"none":raw.Stop.ToString())+" rawSample="+(raw==null?-1:raw.SampleTick)+" demand0="+demand+" minimum0="+minimum+" pathEnabled="+pathEnabled+" sourceAvailable="+sourceAvailable+" selectionAvailable="+selectionAvailable+" targetFailed="+targetFailed+" optional="+optional+" optionalTick="+fullTick+" displayShortTick="+shortTick+" optionalTargetMatches="+optionalTargetMatches+" outcomeTick="+outcomeAt+" outcomeStop="+Get(source,"outcomeStop")+" outcomeLayer="+Get(source,"outcomeLayer")+" outcomeFuture="+Get(source,"outcomeFuture")+" outcomeMatches="+object.Equals(outcomeIdentity,expected)+" budgetMs="+(budget==null?-1:budget.UsedMilliseconds)+" exceeded="+exceeded+" sourceFailure="+sourceFailure+" waitEligible="+pending);
            Require(liveMatches && selectedMatches,"Sync readmission identity changed or selected target became unavailable; another target cannot satisfy this packet oracle.");
            Require(path==null || path.Identity.Equals(expected),"Sync readmission published another target's path.");
            Require(outcomeAt!=now || object.Equals(outcomeIdentity,expected),"Sync readmission Source outcome belongs to another target.");
            return pending;
        }
        private static void PrepareSourceComponent(object host,object source,NPC expected)
        {
            Require(expected!=null && expected.whoAmI>=0 && expected.whoAmI<Main.npc.Length && expected.active && ReferenceEquals(Main.npc[expected.whoAmI],expected),"Sync Source component requires the live original NPC instance.");
            var selection=Get(host,"Selection");var selected=(NpcIdentity)Get(selection,"Target");
            Require((bool)Get(selection,"HasTarget") && selected.Equals(ActualSyncIdentity(host,expected.whoAmI)),"Sync Source component requires the real complete selected identity.");
            Call(source,"Prepare",selected,(long)Main.GameUpdateCount);
        }
        private static void SegmentedBoundaries(object context,object host,object source,NpcPredictionCache cache)
        {
            // Source observation/rebuild components keep every original native
            // GUC and same-capture request. Explicit preparation is separate
            // from the real Host publication/packet coverage above; never wait
            // across a measured interval or prepare before immediate retirement.
            foreach(var n in Main.npc)n.active=false;
            cache.Demand(2,1,120);
            var target=Main.npc[2];target.SetDefaults(14);target.whoAmI=2;target.active=true;target.target=Main.myPlayer;target.spawnNeedsSyncing=false;target.position=new Vector2(800,900);target.velocity=Vector2.Zero;
            NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,target);target.position.X+=2;NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,target);
            var original=cache.Read(2);Require(original!=null && original[1].Vx==2,"Default Source observes directly assigned segmented motion.");
            PrepareSourceComponent(host,source,target);bool equivalent=ReferenceEquals(cache.Read(2),original);
            var before=target.position;target.position.X+=8;var packet=CombatNetworkFixture.Serialize(23,2);target.position=before;CombatNetworkFixture.Receive(packet);
            Require(cache.Read(2)==null && target.position.X==before.X+8,"Original .8 packet applies correction before R postfix invalidation.");
            PrepareSourceComponent(host,source,target);var corrected=cache.Read(2);
            Require(corrected!=null && corrected[0].Bounds.X==target.position.X && corrected[1].Vx==2 && !ReferenceEquals(corrected,original),"Same-time correction moves origin without inventing speed.");
            target.position.X+=3;NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,target);var accelerated=cache.Read(2);
            Require(accelerated!=null && accelerated[1].Vx==3,"Next actual update measures changed speed from corrected baseline.");
            Require(equivalent,"Equivalent same-time Source request retains immutable trajectory.");
            target.width+=2;PrepareSourceComponent(host,source,target);var resized=cache.Read(2);
            Require(resized!=null && resized[0].Bounds.Width==target.width && !ReferenceEquals(resized,accelerated),"Same-time shape change recalculates result.");target.width-=2;
            cache.Release(2);cache.Demand(1,1,30);Call(source,"Prepare",resized.Identity,(long)Main.GameUpdateCount);var shortPath=cache.Read(1);
            cache.Demand(1,1,60);Call(source,"Prepare",resized.Identity,(long)Main.GameUpdateCount);var longer=cache.Read(1);
            Require(shortPath.Count==31 && longer.Count==61 && !ReferenceEquals(shortPath,longer),"Changed same-time consumer horizon cannot reuse incomplete immutable result.");cache.Release(1);cache.Demand(2,1,120);
            target=(NPC)typeof(NPC).GetMethod("NewNPCInstanceInSlot",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,new object[]{2,(byte)(target.generation+1)});
            target.SetDefaults(14);target.whoAmI=2;target.active=true;target.target=Main.myPlayer;target.position=new Vector2(810,900);target.velocity=new Vector2(2,0);NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,target);var fallback=cache.Read(2);
            target.velocity=new Vector2(4,0);PrepareSourceComponent(host,source,target);var changedFallback=cache.Read(2);
            Require(fallback.Quality==JueMingR.Platform.Combat.PredictionQuality.LimitedObservation && changedFallback[1].Vx==4 && !ReferenceEquals(fallback,changedFallback),"Fresh limited observation rechecks actual same-time native velocity.");
            var selected=Main.npc[4];selected.SetDefaults(14);selected.whoAmI=4;selected.active=true;selected.target=Main.myPlayer;selected.position=new Vector2(720,800);selected.velocity=Vector2.Zero;
            NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,selected);var unrelated=cache.Read(2);Require(ReferenceEquals(unrelated.Identity.Token,selected),"Current segmented A replaces previously observed unrelated B.");
            before=target.position;target.position.X+=2;packet=CombatNetworkFixture.Serialize(23,2);target.position=before;CombatNetworkFixture.Receive(packet);
            Require(ReferenceEquals(cache.Read(2),unrelated),"Unrelated old B sync does not revoke current A publication.");PrepareSourceComponent(host,source,selected);
            Require(ReferenceEquals(cache.Read(2),unrelated),"Unrelated old B history correction cannot invalidate equivalent A result reuse.");
            selected.ai[1]=2;PrepareSourceComponent(host,source,selected);var related=cache.Read(2);
            before=target.position;target.position.X+=2;packet=CombatNetworkFixture.Serialize(23,2);target.position=before;CombatNetworkFixture.Receive(packet);
            Require(cache.Read(2)==null,"True current parent B sync still retires A publication.");PrepareSourceComponent(host,source,selected);
            Require(cache.Read(2)!=null && !ReferenceEquals(cache.Read(2),related),"True current dependency correction rebuilds A.");selected.active=false;
            cache.Release(2);
            var worm=target;worm.active=false;var ordinary=Main.npc[3];ordinary.SetDefaults(2);ordinary.whoAmI=3;ordinary.active=true;ordinary.target=Main.myPlayer;ordinary.position=new Vector2(810,900);ordinary.velocity=new Vector2(1,0);
            NativeCombatObservationChecks.Fresh(context,host);PrepareSourceComponent(host,source,ordinary);var normal=cache.Read(0);Require(normal!=null && ReferenceEquals(normal.Identity.Token,ordinary),"Segmented to ordinary directly selects current Source target.");
            Call(source,"ObserveNpcReset",worm);Require(ReferenceEquals(cache.Read(0),normal),"Dormant worm reset cannot revoke new ordinary publication.");
            Call(source,"ObserveNpcQueryUpdate",2,true);Require(ReferenceEquals(cache.Read(0),normal),"Dormant discontinuity cannot clear new ordinary history.");
            Call(source,"ObserveNpcQueryUpdate",3,true);Require(cache.Read(0)==null,"Current dependency still revokes invalid publication.");
            Console.WriteLine("PASS CLOSEOUT default Source direct motion/equivalence, actual .8 correction/changed speed, shape and dormant retirement.");
        }
    }
}
