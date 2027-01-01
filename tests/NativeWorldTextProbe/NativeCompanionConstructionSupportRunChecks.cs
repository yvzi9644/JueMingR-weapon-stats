using System;
using System.Linq;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // No independent upper bank. Every stone used to climb or stand
        // must itself be removed, using the normal local order and hand.
        private static void ConstructionSupportRuns(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action tick)
        {
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var mobility=Get(actor,"Mobility");
            var hook=body.miscEquips[4]=new Item(ItemID.ThornHook);
            bool previous=Main.projHook[hook.shoot];
            Main.projHook[hook.shoot]=true;
            try
            {
                Run("single",new[]{100},false,1);
                Run("strip",Enumerable.Range(57,87).ToArray(),false,1);
                Run("paused-platform",Enumerable.Range(99,21).ToArray(),true,0,platform:true);
                Run("on-top",Enumerable.Range(64,73).ToArray(),true,0);
                Run("separated",new[]{67,77,123,133},false,4);
                Run("mixed-strip",Enumerable.Range(57,87).ToArray(),true,0,mixed:true);
                // At 16 tiles the long pick reaches by jumping. Keep
                // that geometry and also force the hanging path above it.
                foreach (bool direct in new[]{true,false})
                {
                    Run("hanging-slope",new[]{100},false,1,slope:true,direct:direct);
                    Run("hanging-platform",new[]{100},false,1,platform:true,direct:direct);
                    Run("slope-pair",new[]{99,100},false,2,slope:true,direct:direct);
                    Run("slope-pair-reverse",new[]{99,100},false,2,slope:true,reverse:true,direct:direct);
                }
                CheckConstructionLandings(crew,body);
                ConstructionLip(context,host,input,actor,owner,body,other,dispatch,following,tick);
                ConstructionDropChain(context,host,input,actor,owner,body,other,dispatch,following,tick);
                ConstructionShortWing(context,host,input,actor,owner,body,other,dispatch,following,tick);
            }
            finally
            {
                body.RemoveAllGrapplingHooks();
                Main.projHook[hook.shoot]=previous;
            }

            void Run(string name,int[] columns,bool fromAbove,int maxShots,bool mixed=false,
                bool slope=false,bool platform=false,bool reverse=false,bool direct=false)
            {
                const int floor=110;
                int row=floor-(direct ? 16 : slope || platform ? 18 : 23);
                // Each run replaces the test terrain at the same absolute
                // coordinates. Retire the prior world's projectile and
                // blacklist once, never during an order.
                body.RemoveAllGrapplingHooks();
                Call(host,"ClearProjection");
                for (int x=42;x<155;x++)
                for (int y=45;y<119;y++)
                {
                    Main.tile[x,y]=new Tile();
                    if (y>=floor) NativeToolsChecks.Tile(x,y,TileID.Stone);
                }
                foreach (int x in columns)
                    NativeToolsChecks.Tile(x,row,platform || mixed && x>=99 && x<=101 ? TileID.Platforms : TileID.Stone);
                if (slope) Main.tile[columns.Last(),row].slope(3);
                if (mixed) Main.tile[columns.Last(),row].slope(3);
                foreach (var slot in body.inventory) slot.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                // The earlier lethal-cliff case deliberately leaves low
                // life. Start full so natural regeneration cannot conceal
                // damage or turn a no-damage comparison into a false alarm.
                body.statLife=body.statLifeMax2;
                body.immune=false;
                body.immuneTime=0;
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby with no automatic teleport");
                body.Bottom=new Vector2(100*16+8,(fromAbove ? row : floor)*16);
                owner.Bottom=new Vector2(100*16+8,floor*16);
                other.Bottom=new Vector2(45*16,floor*16);
                foreach (var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<3;i++) tick();
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,columns.First(),row-(reverse ? 1 : 0),200,160);
                Call(host,"AcceptRedPointer",false,true,columns.Last(),floor-1,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int ticks=0,shots=0,attached=0,first=0,top=0;
                int isolated=0,longest=0;
                bool live=false,held=false,cutAttached=false,shared=false;
                bool checkedReceipt=false,checkedBinding=false,paused=false;
                int life=body.statLife;
                while (++ticks<=3600 && GetOptional(actor,"TaskWork")!=null)
                {
                    if (name=="paused-platform" && !paused && GetOptional(order,"Perch") is object edge &&
                        GetOptional(edge,"Edge")!=null && GetOptional(edge,"Travel") is object edgeTrip &&
                        ReferenceEquals(GetOptional(Get(order,"Journey"),"current"),edgeTrip) &&
                        (long)Get(Get(order,"Journey"),"sequence")>0)
                    {
                        ticks+=PauseConstructionTravel(crew,actor,order,edge,tick);
                        paused=true;
                    }
                    var before=body.Bottom;
                    var anchor=held ? ((Projectile)Get(mobility,"Hook")).Center.ToTileCoordinates() : default;
                    if (held && columns.Length==1 && (slope || platform) && !checkedBinding)
                    {
                        var work=GetOptional(Get(Get(job,"Current"),"State"),"Work");
                        var receipt=Get(nav,"hookReceipt");
                        if (!checkedReceipt && !(bool)Get(receipt,"Bound") && (bool)Call(receipt,"Matches",body,mobility))
                        {
                            RejectWrongShot(body,mobility,receipt,null);
                            checkedReceipt=true;
                        }
                        if (work!=null && GetOptional(work,"AnchorBinding") is object binding)
                        {
                            RejectWrongShot(body,mobility,receipt,binding);
                            checkedBinding=true;
                        }
                    }
                    if (held && slope && !shared)
                    {
                        var work=GetOptional(Get(Get(job,"Current"),"State"),"Work");
                        if (work!=null && GetOptional(work,"Anchor") is Projectile lease)
                        {
                            // Probe the hand guard after the approach releases
                            // its own independent reservation on the destination.
                            var trip=GetOptional(actor,"TaskTravel");
                            try
                            {
                                Set(actor,"TaskTravel",null);
                                CheckConstructionSharedAnchor(crew,body,owner,lease);
                            }
                            finally { Set(actor,"TaskTravel",trip); }
                            shared=true;
                        }
                    }
                    long read=(long)(GetOptional(order,"Inspected") ?? 0L);
                    tick();
                    // The original projectile update can retract the hook
                    // in this very tick. Observe contact before ItemCheck
                    // and require actual removal, not just a planned strike.
                    if (held && before.Y>row*16 && anchor.Y==row && !Main.tile[anchor.X,row].active())
                        cutAttached=true;
                    if (mixed)
                    {
                        // The last step can briefly be alone while the hand
                        // finishes the lip. It must not survive a trip away.
                        int single=columns.FirstOrDefault(x=>Main.tile[x,row].active() &&
                            !Main.tile[x-1,row].active() && !Main.tile[x+1,row].active());
                        isolated=single>0 ? isolated+1 : 0;
                        longest=Math.Max(longest,isolated);
                        Require(single==0 || Math.Abs(body.Bottom.X/16-single)<6 && isolated<120,
                            $"recover the isolated support before leaving its run x={single} t={ticks} feet={body.Bottom}");
                    }
                    var projectile=(Projectile)GetOptional(mobility,"Hook");
                    bool active=projectile?.active==true;
                    if (active && !live) shots++;
                    live=active;
                    if (live && projectile.ai[0]==2 && !held) attached++;
                    held=live && projectile.ai[0]==2;
                    if (body.Bottom.Y==row*16 && body.velocity.Y==0) top++;
                    if (first==0 && columns.Any(x=>!Main.tile[x,row].active())) first=ticks;
                    Require((long)(GetOptional(order,"Inspected") ?? 0L)-read<=96 &&
                        Vector2.Distance(before,body.Bottom)<24 && !body.dead && !(bool)Get(actor,"Faulted"),
                        "bounded red scan and real continuous movement on "+name);
                }
                if (name=="paused-platform") Require(paused,"an actual platform edge journey was suspended");
                int left=columns.Count(x=>Main.tile[x,row].active());
                Console.WriteLine($"SUPPORT {name} first={first} ticks={ticks} shots={shots} attached={attached} top={top} cutAttached={cutAttached} longest={longest} left={left} feet={body.Bottom} life={life}/{body.statLife}");
                // With a pair, one direction offers a real flat lip and
                // the other can expose the slope. Both are legal arrivals.
                bool reached=direct ? shots==0 && attached==0 && top==0 :
                    columns.Length==1 && (slope || platform) ? cutAttached :
                    top>0 || slope && cutAttached;
                if (!direct && slope && columns.Length==1) Require(shared,"the attached hand checked a shared anchor");
                if (!direct && columns.Length==1 && (slope || platform))
                    Require(checkedReceipt && checkedBinding,"a hanging worker needs the same delivered shot before and after binding");
                Require(first>0 && first<800 && shots<=maxShots && (direct || fromAbove || attached>0) && reached &&
                    left==0 && (string)Get(job,"State")=="succeeded" && body.statLife==life && body.Bottom.Y==floor*16 &&
                    GetOptional(actor,"TaskTravel")==null && GetOptional(actor,"TaskWorldHand")==null && following(),
                    "reach, remove all supports and land before resuming follow on "+name);
                Require(((string)Call(crew,"ConstructionResult",profile)).Contains("整片红图已拆除"),
                    "completed order remains readable after the region retires");
            }
        }
    }
}
