using System;
using System.Linq;
using JueMingR.Features.Blueprint;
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
        // Dispatch the real order. Neither the fixture nor a synthetic
        // movement driver supplies a destination, cut, jump or tool use.
        private static void ConstructionPassage(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            var terrain=Main.tile;
            var drops=Main.item;
            var hits=body.hitTile;
            var accessory=body.armor[3];
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var behavior=profile.Behavior.Clone();
            var map=(RedRegionMap)Get(host,"redMap");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var mobility=Get(actor,"Mobility");
            try
            {
                Terraria.Initializers.WingStatsInitializer.Load();
                Run(false,shallow:true);
                Run(false);
                Run(true);
                Run(true,addWings:true);
                Run(true,buried:true);
            }
            finally
            {
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Main.tile=terrain;
                Main.item=drops;
                body.hitTile=hits;
                body.armor[3]=accessory;
                Call(crew,"SetBehavior",profile.Id,behavior);
            }

            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }

            void Run(bool blocked,bool addWings=false,bool buried=false,bool shallow=false)
            {
                const int floor=100, left=96, top=78, right=115;
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Call(host,"ClearProjection");
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                foreach (var item in body.inventory.Concat(body.armor).Concat(body.miscEquips)) item.TurnToAir();
                // A nearby pickup from the preceding excavation gives
                // the second worker a legitimate way up. Give each case
                // its own drop pool, including the real drops it creates.
                Main.item=Enumerable.Range(0,drops.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                body.hitTile=new HitTile();
                body.itemTime=body.itemAnimation=body.toolTime=0;
                body.controlUseItem=body.channel=false;
                Main.tile=(Tile[,])terrain.Clone();
                for (int x=45;x<150;x++)
                for (int y=42;y<(buried ? 132 : 115);y++)
                {
                    Main.tile[x,y]=new Tile();
                    if (shallow ? y>=floor && (x<left || y>=floor+8) || x==left && y==floor+4 :
                        y>=floor || x>=left && x<=right && y>=top && (!blocked || y==top))
                        NativeToolsChecks.Tile(x,y,TileID.Stone);
                }
                if (blocked) NativeToolsChecks.Tile(left+2,floor-1,TileID.Copper);
                // A one-cell crack brings the real selection to the
                // owner's feet but cannot admit the worker's full body.
                if (buried)
                    for (int y=floor;y<floor+12;y++) Main.tile[left,y]=new Tile();
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby before passage");
                body.Bottom=new Vector2((left-1.5f)*16,floor*16);
                owner.Bottom=new Vector2((left-3)*16,floor*16);
                other.Bottom=new Vector2(59*16,floor*16);
                foreach (var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<5;i++) Tick();
                Call(host,"ToggleRed");
                if (buried)
                {
                    Call(host,"AcceptRedPointer",true,false,left,floor-1,200,160);
                    Call(host,"AcceptRedPointer",false,true,left,floor+11,200,160);
                }
                Call(host,"AcceptRedPointer",true,false,left,shallow ? floor : buried ? floor+12 : top,200,160);
                Call(host,"AcceptRedPointer",false,true,right,shallow ? floor+7 : buried ? floor+15 : floor-1,200,160);
                Call(host,"CommitRed");
                // Replacing Main.tile retires the previous observer asynchronously.
                // The shared footing survey and terrain changes need a live observer.
                var memory=Get(crew,"SharedWorldMemory");
                Until(context,input,()=> (bool)Get(memory,"Ready"));
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                long peak=0;
                long probes=0,reused=0,peakProbes=0,peakReuse=0;
                int ticks=0,swings=0,highest=floor,opening=0;
                int equipped=-1;
                bool reserved=false;
                bool firstTop=false,earlyLoss=false,powered=false;
                for (;ticks<18000 && GetOptional(actor,"TaskWork")!=null;ticks++)
                {
                    long before=(long)Get(order,"Inspected");
                    var feet=body.Bottom;
                    // Change equipment only after a real refusal. The same
                    // blocked face must reopen within this very order.
                    if (addWings && equipped<0 && GetOptional(order,"climbs") is System.Collections.IDictionary failures &&
                        failures.Count>0 && body.velocity.Y==0)
                    {
                        equipped=ticks;
                        body.armor[3]=new Item(ItemID.LongRainbowTrailWings);
                    }
                    float fuel=body.wingTime;
                    Tick();
                    if (GetOptional(order,"Floors") is object survey)
                    {
                        long checks=(long)Get(survey,"Probes"),cached=(long)Get(survey,"Reused");
                        peakProbes=Math.Max(peakProbes,checks-probes);
                        peakReuse=Math.Max(peakReuse,cached-reused);
                        Require(peakProbes<=72 && peakReuse<=512,"shared grant for overlapping footing searches");
                        probes=checks;
                        reused=cached;
                    }
                    if (shallow && GetOptional(order,"Exit") is object exit && GetOptional(exit,"ReturnStep") is Point step)
                        reserved|=step==new Point(left,floor+4);
                    powered|=body.wingTime<fuel;
                    peak=Math.Max(peak,(long)Get(order,"Inspected")-before);
                    Require(!body.dead && Vector2.Distance(feet,body.Bottom)<24 && peak<=96,
                        "bounded passage search, ordinary movement and no death");
                    if (body.velocity.Y==0) highest=Math.Min(highest,(int)(body.Bottom.Y/16));
                    // A repeated native hand can advance to the next
                    // tile before the observer sees the submitted hand.
                    // Read both end rows of the actual excavation.
                    if (!firstTop)
                    for (int x=left;x<=right;x++)
                    {
                        if (!Main.tile[x,top].active()) firstTop=true;
                        if (!blocked && !Main.tile[x,floor-1].active()) earlyLoss=true;
                    }
                    var hand=GetOptional(actor,"TaskWorldHand");
                    if (hand==null || !(bool)Get(hand,"Submitted") || (uint)Get(hand,"NativeAt")!=Main.GameUpdateCount) continue;
                    var piece=(Point)Get(hand,"Point");
                    swings++;
                    Require(piece.X>=left && piece.X<=right && (shallow ? piece.Y==floor+4 : piece.Y>=top && piece.Y<floor),
                        "no advance cutting outside the actual selection");
                    if (!firstTop && !Main.tile[piece.X,piece.Y].active()) opening++;
                }
                Console.WriteLine($"COMPANION passage reserved={reserved} blocked={blocked} wings={equipped} powered={powered} ticks={ticks} uses={swings} high={highest} cuts={opening} earlyLoss={earlyLoss} peak={peak} read={Get(order,"Inspected")} state={Get(job,"State")} feet={body.Bottom} detail={Call(crew,"ConstructionResult",profile)}");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskTravel")==null &&
                    GetOptional(actor,"TaskWorldHand")==null && following() && peak>0,"passage releases to follow");
                if (shallow)
                    Require(reserved && swings>0 && !Main.tile[left,floor+4].active() &&
                        body.Bottom.X<left*16 && Math.Abs(body.Bottom.Y-floor*16)<.5f &&
                        (string)Get(job,"State")=="succeeded","already on bank releases reserved step for the last local pass");
                else if (buried)
                {
                    Console.WriteLine($"COMPANION buried probes={probes} reuse={reused} peak={peakProbes}/{peakReuse}");
                    Require((string)Get(job,"State")=="partial" && swings==0 && probes>0 && reused>probes &&
                        Main.tile[left,floor+12].active() && Main.tile[left+2,floor-1].active(),
                        "adjacent buried work reuses empty footing surveys without cutting a shaft outside the selection");
                }
                else if (addWings)
                    Require(equipped>0 && powered && firstTop && !Main.tile[left+2,floor-1].active() &&
                        Enumerable.Range(left,right-left+1).All(x=>!Main.tile[x,top].active()) &&
                        (string)Get(job,"State")=="succeeded","real mobility change reopens a rejected approach");
                else if (blocked)
                {
                    Console.WriteLine($"COMPANION upper probes={probes} reuse={reused} peak={peakProbes}/{peakReuse}");
                    Require(probes>0 && reused>0,"a high row shares geometry but still exhausts each real candidate");
                    Require((string)Get(job,"State")=="partial" && ticks<1500 && !Main.tile[left+2,floor-1].active() &&
                        Enumerable.Range(left,right-left+1).All(x=>Main.tile[x,top].active()),
                        "unsupported upper face must leave independent low work and stop retrying");
                }
                else
                    Require(firstTop && opening>0 && !earlyLoss && highest<=floor-10 &&
                        (string)Get(job,"State")=="succeeded","cut and climb before taking out the floor");
                long stable=(long)Get(order,"Inspected");
                for (int i=0;i<5;i++) Tick();
                Require((long)Get(order,"Inspected")==stable,"no passage scanning after release");
                if (GetOptional(order,"Floors") is object final)
                    Require((long)Get(final,"Probes")==probes && (long)Get(final,"Reused")==reused,
                        "no footing survey after release");
            }
        }
    }
}
