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
        private enum AscentStock { Normal, Insufficient, Marginal }

        // Only the ground, selection, inventory and initial bodies are set
        // up here. After the ordinary dispatch the fixture observes actual
        // item use, terrain and movement without supplying a waypoint.
        private static void ConstructionAscent(object context,object host,object input,object actor,Player owner,
            Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int floor=96,x=102,top=54;
            int blockedRow=0;
            var crew=Get(context,"Companions");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var map=(RedRegionMap)Get(host,"redMap");
            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }
            void Run(int material,bool tree=false,bool bridge=false,bool blue=false,int gear=0,bool narrow=false,int initial=140,
                bool pair=false,bool wall=false,bool mixed=false,bool distant=false,AscentStock supply=AscentStock.Normal,
                bool bend=false,int spare=0)
            {
                bool shortReturn=tree && initial==36;
                bool passing=tree && material==ItemID.WoodPlatform;
                string name=bend?"bend":distant?"distant":wall?"wall":mixed?"mix-"+(tree?"tree":blue?"blue":"plain")+"-"+initial:pair?"columns":shortReturn?"return-stock":passing?"descent":narrow?"shaft":gear!=0?"gear-"+gear:tree?"living":bridge?"bridge":blue?"blue":material.ToString();
                if (blockedRow!=0) name+="-limited"+(narrow?"-shaft":"");
                Call(host,"ClearProjection");
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Main.item=Enumerable.Range(0,Main.item.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
                for(int i=45;i<150;i++)
                for(int j=30;j<=110;j++)
                {
                    Main.tile[i,j].ClearEverything();
                    if (j>=floor && !(bridge && i>=x-7 && i<=x+5)) NativeToolsChecks.Tile(i,j,TileID.Stone);
                }
                if (narrow)
                    for (int j=top;j<floor-5;j++)
                    {
                        NativeToolsChecks.Tile(x-1,j,TileID.Stone);
                        NativeToolsChecks.Tile(x+2,j,TileID.Stone);
                    }
                if (tree)
                {
                    for(int j=top;j<floor;j++) NativeToolsChecks.Tile(x,j,TileID.LivingWood);
                    for(int j=0;j<4;j++) NativeToolsChecks.Tile(x+1+j,top+2,TileID.LivingWood);
                }
                else NativeToolsChecks.Tile(x+(blue?1:0),top,TileID.Stone);
                // Two far-apart goals in one order. The worker may
                // finish the first descent before building the next.
                if (pair) NativeToolsChecks.Tile(x+20,top,TileID.Stone);
                // The shaft admits one column. Its low wall remains
                // a selected work item after its temporary cover is gone.
                if (wall) Main.tile[x,floor-2].wall=WallID.Wood;
                body.hitTile=new HitTile();
                body.itemTime=body.itemAnimation=body.toolTime=0;
                body.controlUseItem=body.channel=false;
                body.RemoveAllGrapplingHooks();
                if (body.mount.Active) body.mount.Dismount(body);
                foreach (var item in body.inventory.Concat(body.armor).Concat(body.miscEquips)) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.IronPickaxe);
                if (blue && !mixed) body.inventory[2]=new Item(ItemID.StoneBlock);
                if (material!=0 && !mixed)
                {
                    body.inventory[1]=new Item(material){stack=3};
                    body.inventory[3]=new Item(material){stack=initial-3};
                }
                if (wall) body.inventory[2]=new Item(ItemID.IronHammer);
                if (mixed)
                {
                    body.inventory[1]=new Item(ItemID.DirtBlock){stack=initial/2};
                    body.inventory[3]=new Item(ItemID.StoneBlock){stack=initial-initial/2};
                }
                if (gear==ItemID.CreativeWings) body.armor[3]=new Item(gear);
                else if (gear!=0) body.miscEquips[gear==ItemID.GrapplingHook?4:3]=new Item(gear);
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior
                    {Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false}),"ascent standby");
                // A far approach can take longer than the allowance for
                // one jump. The first landing must still permit takeoff.
                body.Bottom=new Vector2((x-(distant?50:14))*16+8,floor*16);
                owner.Bottom=new Vector2((distant ? x-47 : bend ? x-6 : blue ? x+3 : narrow ? x-3 : x-11)*16+8,floor*16);
                other.Bottom=new Vector2((x-23)*16+8,floor*16);
                foreach (var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for(int i=0;i<5;i++) Tick();
                if (blue)
                    Place(context,host,input,Asset(host,
                        new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone},
                        new CaptureCell{X=1,Y=0,Layers=CaptureLayer.Tile,TileType=TileID.Stone},
                        new CaptureCell{X=1,Y=floor-top,Layers=CaptureLayer.Tile,TileType=TileID.Stone}),x,top);
                else
                {
                    Call(host,"ToggleRed");
                    // Keep both players inside the distant order. A
                    // nearby owner and a remote worker would invoke the
                    // dispatch recall before the first movement request.
                    void Select(int left,int firstRow,int right,int lastRow)
                    {
                        Call(host,"AcceptRedPointer",true,false,left,firstRow,200,160);
                        Call(host,"AcceptRedPointer",false,true,right,lastRow,200,160);
                    }
                    if (bend)
                    {
                        // No column spans this connected selection. The
                        // three strokes share edges but never toggle twice.
                        Select(x-3,floor-13,x-3,floor-1);
                        Select(x-3,floor-14,x,floor-14);
                        Select(x,top,x,floor-15);
                    }
                    else Select(distant?x-50:narrow?x:x-8,top,pair?x+24:narrow?x:x+4,floor-1);
                    Call(host,"CommitRed");
                }
                var order=dispatch();
                if (distant) Require(body.Bottom.X<(x-45)*16,"long approach starts without a dispatch recall");
                var job=Get(actor,"TaskWork");
                var work=Get(Get(job,"Current"),"State");
                int ticks=0,spent=0,stock=initial,first=0,changed=0,highest=floor,peak=0,treeDown=0;
                int a=0,b=0,assist=0,firstRemoval=0,last=0,longest=0,previous=0;
                int dirt=initial/2,stone=initial-initial/2,dirtUsed=0,stoneUsed=0,wallDown=0;
                bool overWall=false,checkedWall=false;
                bool CanHammer() => (bool)Call(host,"TryRedDemolition",map.Regions.Single(),x,floor-2,(ushort)1,null);
                if (wall) Require(CanHammer(),"the selected wall is independently available before ascent");
                int lastColumn=-1,switches=0,firstBatch=0,pickedUp=0;
                bool assisted=false,across=false,combined=false;
                bool airDamage=false,retainedStone=false,turned=false;
                int life=body.statLife;
                object plan=null;
                int N(string key)=>plan==null?0:(int)Get(plan,key);
                while(GetOptional(actor,"TaskWork")!=null && ++ticks<17000)
                {
                    float startX=body.Bottom.X;
                    float wing=body.wingTime;
                    var removal=pair && plan!=null?GetOptional(plan,"Debt"):null;
                    Tick();
                    if (mixed || bend) Require(body.statLife>=life,name+" no damage during work or withdrawal");
                    if (distant && first==0) Require(Math.Abs(startX-body.Bottom.X)<16,
                        "normal movement to the launch, no recall or teleport");
                    var hook=GetOptional(Get(actor,"Mobility"),"Hook") as Projectile;
                    if (hook?.active==true && hook.owner==body.whoAmI)
                    {
                        int index=Main.ProjectileUpdateLoopIndex;
                        try { Main.ProjectileUpdateLoopIndex=hook.whoAmI; hook.Update(hook.whoAmI); }
                        finally { Main.ProjectileUpdateLoopIndex=index; }
                    }
                    if (spent>0 && changed==0 && body.Bottom.Y/16<floor-spent-4)
                        combined|=gear==ItemID.GrapplingHook ? hook?.active==true && hook.ai[0]==2f :
                            gear==ItemID.CreativeWings ? body.wingTime<wing : body.mount.Active;
                    plan=GetOptional(order,"Scaffold");
                    if (removal!=null && (bool)Get(removal,"Removed"))
                    {
                        int column=((Point)Get(removal,"StepCell")).X;
                        if (lastColumn!=-1 && column!=lastColumn) switches++;
                        lastColumn=column;
                    }
                    highest=Math.Min(highest,(int)(body.Bottom.Y/16));
                    if(Main.tile[x,top].active()==blue && changed==0) changed=ticks;
                    if (mixed && changed==0 && !blue && body.velocity.Y!=0)
                    {
                        int hit=body.hitTile.TryFinding(x,top,1);
                        airDamage|=hit>=0 && body.hitTile.data[hit].damage>0;
                    }
                    if (bend && changed==0 && body.Bottom.X>x*16 && body.Bottom.Y<(floor-15)*16)
                        turned|=Enumerable.Range(x-3,4).All(i=>Main.tile[i,floor-14].nactive());
                    // Empty slots can receive ordinary drops from the
                    // subject. Count the actual material across both
                    // stacks, separately from any subsequent pickup.
                    int remaining=0;
                    for(int i=0;i<CompanionBehavior.MainInventorySlots;i++)
                        if(body.inventory[i].type==material || mixed && body.inventory[i].type==ItemID.StoneBlock) remaining+=body.inventory[i].stack;
                    if (wall)
                    {
                        var current=Main.tile[x,floor-2];
                        overWall|=current.nactive() && current.wall==WallID.Wood;
                        if (!checkedWall && current.nactive() && N("Confirmed")>2)
                        {
                            Require(!CanHammer() && !(bool)Call(host,"TryCrewDemolition",map.Regions.Single(),x,floor-2,(ushort)1,null,other),
                                "other automatic hands defer while the support is occupied");
                            checkedWall=true;
                        }
                        if (current.wall==0 && wallDown==0)
                        {
                            Require(!current.active() && N("Removed")==N("Confirmed"),
                                "the original wall can only be hammered after the descent");
                            wallDown=ticks;
                        }
                    }
                    if (mixed)
                    {
                        int soil=0;
                        for(int i=0;i<CompanionBehavior.MainInventorySlots;i++)
                            if(body.inventory[i].type==ItemID.DirtBlock) soil+=body.inventory[i].stack;
                        dirtUsed+=Math.Max(0,dirt-soil);
                        stoneUsed+=Math.Max(0,stone-(remaining-soil));
                        dirt=soil;
                        stone=remaining-soil;
                        if (blue && changed==0 && N("Confirmed")>0)
                        {
                            Require(stone>=1,"formal stone remains until native placement");
                            retainedStone|=remaining==spare+1;
                        }
                    }
                    if(material!=0 && remaining<stock)
                    {
                        spent+=stock-remaining;
                        if (first==0)
                        {
                            first=ticks;
                            a=(int)(body.Bottom.X/16);
                            Require(a>=x-8 && a<=x+4,"worker actually traveled to the launch column");
                        }
                        if (tree && !passing && treeDown!=0 && assist==0)
                        {
                            b=(int)(body.Bottom.X/16);
                            assist=ticks;
                            Require(b!=a && Main.tile[a,floor-1].active(),"original support retained while starting the second");
                        }
                    }
                    if (shortReturn && remaining>stock) pickedUp+=remaining-stock;
                    stock=remaining;
                    peak=Math.Max(peak,N("Placed")-N("Removed"));
                    if (tree && changed!=0 && treeDown==0 &&
                        Enumerable.Range(top,floor-top).All(j=>!Main.tile[x,j].active()) &&
                        Enumerable.Range(x+1,4).All(i=>!Main.tile[i,top+2].active())) treeDown=ticks;
                    if (bridge && body.Bottom.X/16>x-6 && body.Bottom.Y<floor*16 &&
                        Main.tile[x-7,floor-1].active()) across=true;
                    if (tree && firstRemoval==0 && N("Removed")>0)
                    {
                        firstRemoval=ticks;
                        firstBatch=N("Confirmed");
                        assisted=b>0 && body.Bottom.Y<=(top+16)*16 && Math.Abs(body.Bottom.X/16-b)<1.5f &&
                            Main.tile[b,(int)(body.Bottom.Y/16)].active() && !Main.tile[a,top+6].active();
                    }
                    int progress=N("Confirmed")+N("Removed")+(int)Get(work,"Moves");
                    if(progress!=previous) { previous=progress; last=ticks; }
                    longest=Math.Max(longest,ticks-last);
                }
                var outcome=(string)Get(job,"State");
                if (wall || mixed) Console.WriteLine($"MIX {name} state={outcome} dirtUsed={dirtUsed} stoneUsed={stoneUsed} overWall={overWall} wallDown={wallDown} left={Main.tile[x,floor-2].wall}");
                Console.WriteLine($"ASCENT {name} ticks={ticks} state={outcome} first={first} spent={spent} highest={highest} top={changed} treeDown={treeDown} assist={assist} removal={firstRemoval} gap={longest} combined={combined} peak={peak} switches={switches} firstBatch={firstBatch} pickedUp={pickedUp} "+
                    $"placed={N("Placed")} confirmed={N("Confirmed")} removed={N("Removed")} feet={body.Bottom/16}");
                Require(!body.dead && ticks<17000 && following() && GetOptional(actor,"TaskWork")==null,name+" returns control");
                if (wall) Require(overWall && checkedWall && wallDown>changed && Main.tile[x,floor-2].wall==0,
                    "the exposed original wall returns to the red scan");
                if (supply==AscentStock.Insufficient || supply==AscentStock.Marginal && outcome=="partial")
                {
                    Require(outcome=="partial" && spent==0 && N("Placed")==0 && changed==0 && stock==initial &&
                        dirtUsed==0 && stoneUsed==0 && body.statLife==life && Math.Abs(body.Bottom.Y-floor*16)<.5f &&
                        Main.tile[(int)(body.Bottom.X/16),floor].nactive() && GetOptional(actor,"TaskWorldHand")==null,
                        name+" no spending with too few free blocks");
                    return;
                }
                if (mixed)
                {
                    // Check individual debits before pickups can conceal
                    // a missing reserve or payment from the wrong stack.
                    int total=initial-spare;
                    int soil=Math.Min(initial/2,total-(blue ? 1 : 0));
                    Require(spent==total && dirtUsed==soil && stoneUsed==total-soil,
                        name+" exact debits across both material types");
                }
                if (mixed && blue) Require(retainedStone && Main.tile[x,top].type==TileID.Stone,
                    "the last stone is spent on the projection");
                if (mixed && !blue && !tree && spent<36)
                    Require(airDamage,"actual airborne pick damage after the last short lift");
                if (shortReturn)
                {
                    // A full shaft would spend everything on the way up.
                    // The first flight must be shorter. A later flight
                    // may reuse actual pickups after paying down the
                    // first, even to the point of completing the tree.
                    bool done=outcome=="succeeded" && changed>firstRemoval && treeDown>=changed;
                    bool partial=outcome=="partial" && changed==0 && spent<initial;
                    Require((done || partial) && (int)Get(work,"Moves")>0 &&
                        firstBatch>0 && firstBatch<initial && firstRemoval>first &&
                        spent<=initial+pickedUp && pickedUp<=N("Removed") && peak<=initial &&
                        N("Confirmed")==spent && N("Removed")==spent && !Main.tile[x,floor-1].active() &&
                        Math.Abs(body.Bottom.Y-floor*16)<.5f && longest<600,
                        "initial return stock limits the first ascent and reuse needs actual recovery");
                    return;
                }
                if (material==0)
                {
                    Require(outcome=="partial" && changed==0 && N("Placed")==0,"no invisible steps without stock");
                    return;
                }
                string report=(string)Call(crew,"ConstructionResult",profile);
                Require(report!=null && report.Contains("已拆除 "+N("Removed")+" 格脚手架。") &&
                    report.Contains("已从脚手架撤回。"),name+" visible recovery accounting");
                int supports=spent-(mixed && blue ? 1 : 0);
                Require(first>0 && changed>first && highest<=top+8 && (passing ? peak>1 : gear==0 ? peak>20 : combined && spent<36) && N("Confirmed")==supports &&
                    N("Removed")==supports && outcome=="succeeded" && Math.Abs(body.Bottom.Y-floor*16)<.5f &&
                    Main.tile[(int)(body.Bottom.X/16),floor].nactive() && (bool)Get(plan,"Home"),
                    name+" autonomous remote ascent, high work, clean descent and landing");
                if (pair) Require(spent>60 && switches==1,
                    "two independent platform towers cleared without alternating every row");
                if (passing) Require(firstRemoval>changed && firstRemoval<treeDown,
                    "a spent platform is reclaimed on the way down while lower work is still pending");
                else if (tree) Require(treeDown>changed && assist>treeDown && firstRemoval>assist && assisted,
                    "A remains until the tree is gone, B supports the first high removal");
                if (bridge) Require(across,"an actual temporary crossing over missing ground");
                if (bend) Require(turned && Math.Abs(body.Bottom.X/16-(x-3))<1,
                    "crossed on the raised deck and backed down the lower column");
                for(int i=distant?x-50:x-8;i<=x+(pair?24:5);i++)
                for(int j=top;j<floor;j++)
                    Require(Main.tile[i,j].active()==(blue && j==top && (i==x || i==x+1) ||
                        narrow && j<floor-5 && (i==x-1 || i==x+2)),name+" exact final world");
                Require(longest<600 && GetOptional(actor,"TaskWorldHand")==null,name+" productive intervals and released hand");
                var seen=(System.Collections.IDictionary)Get(plan,"Seen");
                if (blockedRow!=0)
                    foreach (Point p in seen.Keys) Require(p.Y>blockedRow,name+" never builds through the exclusion");
                if (bend)
                    foreach (Point p in seen.Keys)
                        Require(p.Y==floor-14 ? p.X>=x-3 && p.X<=x : p.X==(p.Y>floor-14 ? x-3 : x),
                            "every temporary edit stayed on the selected strokes");
                foreach(var cell in seen.Values) Require(GetOptional(cell,"Watch")==null,name+" no live watches");
#if DEBUG
                var reads=N("Reads");
                Console.WriteLine($"ASCENT-COST {name} reads={reads} peak={N("PeakReads")}");
                Require(reads>0 && reads<1000*spent && N("PeakReads")<1000,name+" bounded geometry per link and update");
                for(int i=0;i<120;i++) Tick();
                Require(reads==N("Reads") && following() && GetOptional(actor,"TaskWork")==null,name+" idle follow after cleanup");
#endif
            }
            Run(ItemID.DirtBlock,true,initial:36);
            Run(ItemID.WoodPlatform,true);
            Run(ItemID.DirtBlock,narrow:true);
            Run(ItemID.DirtBlock);
            Run(0);
            Run(ItemID.DirtBlock,true);
            Run(ItemID.WoodPlatform);
            Run(ItemID.WoodPlatform,blue:true);
            Run(ItemID.DirtBlock,bridge:true);
            Terraria.Initializers.WingStatsInitializer.Load();
            int shot=new Item(ItemID.GrapplingHook).shoot;
            bool old=Main.projHook[shot];
            try
            {
                Main.projHook[shot]=true;
                Run(ItemID.WoodPlatform,gear:ItemID.GrapplingHook);
                Run(ItemID.WoodPlatform,gear:ItemID.CreativeWings);
                Run(ItemID.WoodPlatform,gear:ItemID.HoneyedGoggles);
            }
            finally { Main.projHook[shot]=old; }
            Run(ItemID.Rope);
            Run(ItemID.WoodPlatform,pair:true);
            Run(ItemID.DirtBlock,narrow:true,wall:true);
            Run(ItemID.DirtBlock,mixed:true,initial:36);
            Run(ItemID.DirtBlock,mixed:true,initial:35);
            Run(ItemID.DirtBlock,mixed:true,initial:28);
            Run(ItemID.DirtBlock,mixed:true,initial:8,supply:AscentStock.Insufficient);
            Run(ItemID.DirtBlock,mixed:true,initial:36,blue:true);
            Run(ItemID.DirtBlock,mixed:true,initial:30,blue:true);
            Run(ItemID.DirtBlock,mixed:true,initial:8,blue:true,supply:AscentStock.Insufficient);
            // With only 27 free steps, a forced climb either fell with
            // supports left behind or repeated a fruitless ascent. A new
            // route must pass the full work and return checks above.
            Run(ItemID.DirtBlock,mixed:true,initial:27,supply:AscentStock.Marginal);
            Run(ItemID.DirtBlock,mixed:true,initial:28,blue:true,supply:AscentStock.Marginal);
            Run(ItemID.DirtBlock,mixed:true,initial:66,tree:true);
            Run(ItemID.DirtBlock,mixed:true,initial:65,tree:true,spare:1);
            Run(ItemID.DirtBlock,mixed:true,initial:64,tree:true);
            Run(ItemID.DirtBlock,bend:true);
            Run(ItemID.WoodPlatform,distant:true);
            // The last legal row supports a jump even with surplus
            // materials. Block building only, leaving the air lane open.
            var zones=HarmonyLib.AccessTools.Field(crew.GetType().Assembly.GetType(
                "JueMingR.TerrariaHost.Companions.CompanionZones",true),"current");
            var original=zones.GetValue(null);
            try
            {
                blockedRow=top+6;
                NativeCompanionVerticalFollowChecks.PublishZone(crew,x-12,blockedRow,x+12,blockedRow,"Build",
                    (bool)Get(original,"ForbidBuild"));
                Run(ItemID.DirtBlock,mixed:true,initial:35);
                Run(ItemID.DirtBlock,mixed:true,initial:36,spare:1);
                Run(ItemID.DirtBlock,mixed:true,initial:40,narrow:true,spare:5);
                Run(ItemID.DirtBlock,mixed:true,initial:37,blue:true,spare:1);
                Run(ItemID.DirtBlock,mixed:true,initial:42,bend:true,spare:4);
            }
            finally { zones.SetValue(null,original); }
        }
    }
}
