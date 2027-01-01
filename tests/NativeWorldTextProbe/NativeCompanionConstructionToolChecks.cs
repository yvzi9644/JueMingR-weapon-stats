using System;
using System.Reflection;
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
        // Same two islands, actual worker input. Only the wall and shaping
        // cases change the layer. A pressed frame isn't a productive strike.
        private static void ConstructionTool(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int floor=110, left=100, x=103;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var original=profile.Behavior.Clone();
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var mobility=Get(actor,"Mobility");
            var terrain=Main.tile;
            var hits=body.hitTile;
            var hookSlot=body.miscEquips[4];
            var wingSlot=body.armor[3];
            var ride=body.miscEquips[3];
            try
            {
                Terraria.Initializers.WingStatsInitializer.Load();
                Run(ItemID.IronPickaxe);
                Run(ItemID.IronPickaxe,shortWing:true);
                Run(ItemID.CopperPickaxe,shortWing:true,basic:true);
                Run(ItemID.SolarFlarePickaxe,shortWing:true);
                Run(ItemID.WoodenHammer,wall:true);
                Run(ItemID.LunarHamaxeSolar,wall:true);
                Run(ItemID.WoodenHammer,shape:true);
                Run(ItemID.LunarHamaxeSolar,shape:true);
                Run(ItemID.CopperPickaxe,bare:true,height:7);
                Run(ItemID.CopperPickaxe,bare:true,height:11);
                Run(ItemID.SolarFlarePickaxe,bare:true,height:11,alternative:ItemID.CopperPickaxe);
                Run(ItemID.CopperPickaxe,bare:true,height:14,unreachable:true);
                Run(ItemID.IronPickaxe,interrupt:true);
                Run(ItemID.WoodenHammer,bare:true,height:0,wall:true,unreachable:true,blockedWall:true);
                Run(ItemID.CopperPickaxe,bare:true,height:4,wall:true,unreachable:true);
                Plant(false,false,false);
                Plant(true,false,false);
                Plant(false,true,false);
                Plant(false,false,true);
                RoofExit();
                HangingReturn();
                Adjacent(-1);
                Adjacent(1);
                Boundary();
            }
            finally
            {
                body.RemoveAllGrapplingHooks();
                body.miscEquips[3]=ride;
                body.miscEquips[4]=hookSlot;
                body.armor[3]=wingSlot;
                body.hitTile=hits;
                Main.tile=terrain;
                Call(crew,"SetBehavior",profile.Id,original);
                Call(host,"ClearProjection");
            }

            void Run(int type,bool shortWing=false,bool basic=false,bool bare=false,int height=23,
                bool wall=false,bool shape=false,bool unreachable=false,bool interrupt=false,int alternative=0,bool blockedWall=false)
            {
                int y=floor-height;
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                Main.tile=(Tile[,])terrain.Clone();
                for (int i=42;i<155;i++)
                    for (int j=45;j<119;j++)
                    {
                        Main.tile[i,j]=new Tile();
                        if (j>=floor || j==y && (i==left || i==x && !wall || shape && i==x+1))
                            NativeToolsChecks.Tile(i,j,TileID.Stone);
                    }
                if (wall) Main.tile[x,y].wall=WallID.Stone;
                foreach (var item in body.inventory) item.TurnToAir();
                // Present the slower candidate first. Inspect the tool
                // at native use, not the slot proposed before the trip.
                body.inventory[0].SetDefaults(alternative==0 ? type : alternative);
                if (alternative!=0) body.inventory[1].SetDefaults(type);
                body.armor[3]=new Item(bare ? 0 : shortWing ? ItemID.CreativeWings : ItemID.LongRainbowTrailWings);
                body.miscEquips[3]=new Item();
                body.miscEquips[4]=new Item(bare ? 0 : basic ? ItemID.GrapplingHook : ItemID.ThornHook);
                int shoot=body.miscEquips[4].shoot;
                bool old=Main.projHook[shoot];
                try
                {
                    if (shoot!=0) Main.projHook[shoot]=true;
                    // Neither a previous worker nor an earlier run gets
                    // to supply the first hit on this copy of the target.
                    body.hitTile=new HitTile();
                    Call(host,"ClearProjection");
                    Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                        Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                    }),"standby before tool dispatch");
                    var start=new Vector2(left*16+8,floor*16);
                    body.Bottom=owner.Bottom=start;
                    other.Bottom=new Vector2(68*16,floor*16);
                    foreach (var p in new[]{owner,body,other})
                    {
                        p.velocity=Vector2.Zero;
                        p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                    }
                    Call(nav,"ResetPosition");
                    Call(mobility,"Reset",Get(actor,"Generation"));
                    NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                    for (int i=0;i<3;i++) Tick();
                    if (type==ItemID.IronPickaxe && !shortWing && !interrupt) LandingChoice(y);
                    // The two reach comparisons share an approach bank.
                    // The older cases still require the upper exit.
                    owner.Bottom=bare && (height==11 || wall) ? start : start-new Vector2(0,height*16);
                    if (blockedWall) owner.Bottom=new Vector2(x*16+8,y*16);
                    if (shape)
                    {
                        Place(context,host,input,Asset(host,
                            new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone,HalfBrick=true},
                            new CaptureCell{X=1,Layers=CaptureLayer.Tile,TileType=TileID.Stone},
                            new CaptureCell{X=1,Y=height,Layers=CaptureLayer.Tile,TileType=TileID.Stone}),x,y);
                    }
                    else
                    {
                        Call(host,"ToggleRed");
                        Call(host,"AcceptRedPointer",true,false,x,y,200,160);
                        Call(host,"AcceptRedPointer",false,true,x,Math.Max(y,floor-1),200,160);
                        Call(host,"CommitRed");
                    }
                    var order=dispatch();
                    var job=Get(actor,"TaskWork");
                    Require(!(bool)Get(order,"Recalling") && body.Bottom==start && !body.mount.Active &&
                        body.rocketBoots==0 && (bare ? body.wingTimeMax==0 : body.wingTimeMax>0),
                        "tool check begins at actual takeoff");
                    int ticks=0, applications=0, prior=0, lastKey=-1, shots=0, rises=0;
                    bool swapped=false, committed=false, resumed=false;
                    bool checkRelease=bare && height==11 && type==ItemID.CopperPickaxe;
                    bool Changed() => wall ? Main.tile[x,y].wall==0 :
                        shape ? Main.tile[x,y].halfBrick() : !Main.tile[x,y].active();
                    while (GetOptional(actor,"TaskWork")!=null && ticks<1200)
                    {
                        ticks++;
                        long before=(long)(GetOptional(order,"Inspected")??0L);
                        var from=body.Bottom;
                        Tick();
                        Require((long)(GetOptional(order,"Inspected")??0L)-before<=96 &&
                            Vector2.Distance(from,body.Bottom)<24 && !body.dead && !body.mount.Active,
                            "bounded planning, native body and no recall");
                        if (from.Y==start.Y && body.velocity.Y<0)
                        {
                            rises++;
                            if (rises>1 && prior>0 && !Changed()) resumed=true;
                        }
                        var hook=(Projectile)GetOptional(mobility,"Hook");
                        if (hook?.active==true && hook.owner==body.whoAmI && hook.key==(int)Get(mobility,"HookKey"))
                        {
                            if (lastKey!=(int)hook.key) { lastKey=(int)hook.key; shots++; }
                            int index=Main.ProjectileUpdateLoopIndex;
                            try { Main.ProjectileUpdateLoopIndex=hook.whoAmI; hook.Update(hook.whoAmI); }
                            finally { Main.ProjectileUpdateLoopIndex=index; }
                        }
                        var hand=GetOptional(actor,"TaskWorldHand");
                        if (checkRelease && hand==null && GetOptional(actor,"TaskTravel") is object trip &&
                            GetOptional(Get(Get(job,"Current"),"State"),"Work") is object active &&
                            GetOptional(active,"Arrival")!=null && GetOptional(active,"Hand")==null)
                        {
                            // Deliver a completed defence window between
                            // navigation and the next genuine tool update.
                            // No movement or item checks are synthesized.
                            var task=Get(job,"Current");
                            var beforeRelease=Get(active,"Started");
                            Set(order,"LastThreat",unchecked(Main.GameUpdateCount-36u));
                            Require(!(bool)Call(crew,"HoldConstructionForDefense",task,Get(task,"State")) &&
                                ReferenceEquals(GetOptional(actor,"TaskTravel"),trip) &&
                                ReferenceEquals(GetOptional(Get(task,"State"),"Work"),active) &&
                                Get(active,"Started").Equals(beforeRelease),
                                "a defence handoff preserves the unissued trip and its original age");
                            checkRelease=false;
                        }
                        bool native=hand!=null && (bool)Get(hand,"Submitted") && (uint)Get(hand,"NativeAt")==Main.GameUpdateCount;
                        if (native) Require(!swapped && (int)Get(hand,"Type")==type,"no strike after tool removal");
                        committed|=native;
                        int slot=body.hitTile.TryFinding(x,y,wall ? 2 : 1);
                        int damage=slot<0 ? 0 : body.hitTile.data[slot].damage;
                        if (damage>prior && !Changed()) applications++;
                        prior=damage;
                        if (interrupt && !swapped && damage>0)
                        {
                            body.inventory[0]=new Item();
                            swapped=true;
                        }
                    }
                    Require(!checkRelease,"exercise defence handoff on the real copper ascent");
                    bool success=!interrupt && !unreachable;
                    string state=(string)Get(job,"State");
                    Console.WriteLine($"COMPANION tool={type} height={height} short={shortWing} basic={basic} bare={bare} wall={wall} shape={shape} native={committed} swapped={swapped} priorHits={applications} rises={rises} resumed={resumed} shots={shots} ticks={ticks} changed={Changed()} state={state}");
                    Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskTravel")==null &&
                        GetOptional(actor,"TaskWorldHand")==null && following() && Main.tile[left,y].active() &&
                        Changed()==success && (state=="succeeded")==success && committed!=unreachable && swapped==interrupt,
                        "actual layer, order, hand and travel after tool work");
                    if (wall && unreachable)
                    {
                        // The mining consumer must never flatten the owner's
                        // support to reach its wall. Check the final notice,
                        // not an intermediate candidate or inventory count.
                        string notice=(string)Call(crew,"ConstructionResult",profile);
                        Console.WriteLine($"COMPANION blockedWall={blockedWall} notice={notice}");
                        Require(notice.Contains("前景挡住了拆墙操作")==blockedWall &&
                            notice.Contains("缺少合适的拆除工具")==!blockedWall &&
                            (!blockedWall || Main.tile[x,y].active() && !Main.tile[x,y].halfBrick() &&
                                Main.tile[x,y].slope()==0 && Main.tile[x,y].type==TileID.Stone && rises==0),
                            "distinguish an occupied foreground from a missing hammer");
                    }
                    if (success)
                    {
                        if (bare && height==7 && type==ItemID.CopperPickaxe)
                            Require(resumed && rises<=4 && ticks<400 && body.Bottom.Y<=y*16+1,
                                "a useful step-up must return to the upper bank after mining");
                        if (bare && height==11 && type==ItemID.CopperPickaxe)
                            Require(resumed && rises<=3 && ticks<300,
                                "use partial native damage across jumps within one attempt");
                        bool single=shape || type==ItemID.SolarFlarePickaxe || type==ItemID.LunarHamaxeSolar;
                        Require(single ? applications==0 : applications==2,"native damage on a fresh target");
                        Require(shots<=1 && (type!=ItemID.IronPickaxe ||
                            (shortWing ? shots==1 : rises==1)) && (!basic || rises<=1 || rises==2 && resumed),
                            "one ascent when sustainable and a fresh ascent after real partial damage");
                    }
                    var region=((RedRegionMap)Get(host,"redMap")).At(x,y);
                    if (region!=null) Require(!success && (bool)Call(host,"RetireRedRegion",region),"retire failed fixture");
                }
                finally { Main.projHook[shoot]=old; }
            }

            // Exercise both actual consumptions and two ways they can be
            // unavailable. The planning site never gets to edit this tile.
            void Plant(bool existing,bool missing,bool reserved)
            {
                const int y=floor-1;
                Main.tile=(Tile[,])terrain.Clone();
                for (int i=42;i<155;i++)
                    for (int j=45;j<119;j++)
                    {
                        Main.tile[i,j]=new Tile();
                        if (j>=floor) NativeToolsChecks.Tile(i,j,TileID.Stone);
                    }
                if (existing) NativeToolsChecks.Tile(x,y,TileID.Mud);
                foreach (var item in body.inventory) item.TurnToAir();
                var mud=body.inventory[0];
                var seed=body.inventory[1];
                if (!missing) { mud.SetDefaults(ItemID.MudBlock); mud.stack=3; }
                seed.SetDefaults(ItemID.JungleGrassSeeds);
                seed.stack=3;
                seed.favorited=reserved;
                body.Bottom=owner.Bottom=new Vector2(left*16+8,floor*16);
                body.velocity=owner.velocity=Vector2.Zero;
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                Call(host,"ClearProjection");
                Place(context,host,input,Asset(host,new CaptureCell{Layers=CaptureLayer.Tile,
                    TileType=TileID.JungleGrass}),x,y);
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int ticks=0;
                bool sawBase=false;
                while (GetOptional(actor,"TaskWork")!=null && ticks++<600)
                {
                    long inspected=(long)Get(order,"Inspected");
                    Tick();
                    Require((long)Get(order,"Inspected")-inspected<=16,"seed planning stays in the page allowance");
                    if (Main.tile[x,y].active() && Main.tile[x,y].type==TileID.Mud) sawBase=true;
                }
                bool canPlant=!missing && !reserved;
                string result=(string)Call(crew,"ConstructionResult",profile);
                Console.WriteLine($"COMPANION seed existing={existing} missing={missing} reserved={reserved} " +
                    $"ticks={ticks} base={sawBase} final={Main.tile[x,y].type} debit={(missing ? 0 : 3-mud.stack)},{3-seed.stack} result={result}");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && following() && ((string)Get(job,"State")=="succeeded")==canPlant &&
                    Main.tile[x,y].active()==canPlant && (!canPlant || sawBase && Main.tile[x,y].type==TileID.JungleGrass) &&
                    (missing ? mud.IsAir : mud.stack==(canPlant && !existing ? 2 : 3)) &&
                    seed.stack==(canPlant ? 2 : 3) && seed.favorited==reserved &&
                    (!missing || result.Contains("基底方块")),"native seed base, exact debit and protected stock");
                Call(host,"ClearProjection");
            }

            // Check the same candidate before the hand asks vanilla to
            // place a block. The roof, takeoff and both sweeps must exist.
            void RoofExit()
            {
                const int roofX=100,y=85;
                var saved=body.position;
                var originalVelocity=body.velocity;
                var method=crew.GetType().GetMethod("CanExitAbove",BindingFlags.NonPublic|BindingFlags.Static);
                var tile=new Rectangle(roofX*16,y*16,16,16);
                bool Exit() => (bool)method.Invoke(null,new object[]{actor,body.Hitbox,tile});
                try
                {
                    for (int i=roofX-5;i<=roofX+5;i++)
                        for (int j=y-4;j<=y+9;j++) Main.tile[i,j]=new Tile();
                    body.Bottom=new Vector2(roofX*16+8,(y+4)*16);
                    body.velocity=Vector2.Zero;
                    NativeToolsChecks.Tile(roofX,y+4,TileID.Stone);
                    NativeToolsChecks.Tile(roofX-1,y,TileID.Stone);
                    Require(!Exit(),"an opening without a supported takeoff is not an exit");
                    NativeToolsChecks.Tile(roofX+1,y+4,TileID.Stone);
                    Require(Exit(),"the adjoining shaft and real roof admit a return");
                    NativeToolsChecks.Tile(roofX+1,y,TileID.Stone);
                    Require(!Exit(),"a closed shaft cannot support the return");
                    Main.tile[roofX+1,y].ClearEverything();
                    NativeToolsChecks.Tile(roofX+1,y-2,TileID.Stone);
                    Require(!Exit(),"low ceiling excludes the landing sweep");
                    Main.tile[roofX+1,y-2].ClearEverything();
                    Main.tile[roofX-1,y].ClearEverything();
                    Require(!Exit(),"the proposed tile is not a pre-existing landing");
                    NativeToolsChecks.Tile(roofX-1,y,TileID.Stone);
                    Main.tile[roofX,y+4].ClearEverything();
                    Main.tile[roofX+1,y+4].ClearEverything();
                    body.Bottom=new Vector2(roofX*16+8,(y+10)*16);
                    NativeToolsChecks.Tile(roofX,y+10,TileID.Stone);
                    NativeToolsChecks.Tile(roofX+1,y+10,TileID.Stone);
                    Require(!Exit(),"a supported open shaft above the real bare jump is not an exit");
                    Console.WriteLine("PASS construction eave, real takeoff, sealed shaft, headroom, lift and roof support");
                }
                finally { body.position=saved; body.velocity=originalVelocity; }
            }

            // The old takeoff is just below the actor, but not under
            // the proposed hook. Only contact columns can receive a fall.
            void HangingReturn()
            {
                const int col=117,row=90;
                var method=crew.GetType().GetMethod("CanSettleUnderHook",BindingFlags.NonPublic|BindingFlags.Static);
                var saved=body.position;
                var face=new Point(col,row);
                var target=new BlueprintProjectionBounds(col-1,row-2,1,1);
                bool Safe() => (bool)method.Invoke(null,new object[]{body,face,target});
                try
                {
                    NativeToolsChecks.Tile(col,row,TileID.Stone);
                    NativeToolsChecks.Tile(col-2,row+9,TileID.Stone);
                    body.Bottom=new Vector2((col-2)*16+8,(row+9)*16);
                    NativeToolsChecks.Tile(col+1,row+13,TileID.Stone);
                    Main.tile[col+1,row+13].slope(1);
                    Require(!Safe(),"a side launch does not protect an unverified slope below the hook");
                    NativeToolsChecks.Tile(col,row+10,TileID.Stone);
                    Require(Safe(),"a surviving flat shelf below the contact can receive the worker");
                    Main.tile[col,row+10].ClearEverything();
                    Require(!Safe(),"removing the shelf invalidates that hanging offer");
                    Console.WriteLine("PASS construction hook release rechecks the contact column");
                }
                finally { body.position=saved; }
            }

            void Adjacent(int dir)
            {
                // A one-tile approach can brake on the wrong side of
                // the native hand column. Exercise both leading edges
                // with a real unresolved far order and ordinary movement.
                Main.tile=(Tile[,])terrain.Clone();
                for (int i=42;i<155;i++)
                    for (int j=45;j<119;j++)
                    {
                        Main.tile[i,j]=new Tile();
                        if (j>=floor) NativeToolsChecks.Tile(i,j,TileID.Stone);
                    }
                foreach (var item in body.inventory) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.CopperPickaxe);
                body.hitTile=new HitTile();
                body.Bottom=owner.Bottom=new Vector2(left*16-dir*(body.width*.5f-1.25f),floor*16);
                body.velocity=owner.velocity=Vector2.Zero;
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                Call(host,"ClearProjection");
                for (int i=0;i<3;i++) Tick();
                var reach=(Terraria.DataStructures.TileReachCheckSettings)Call(crew,"ActorTileReach",body);
                int boost=body.inventory[0].tileBoost;
                reach.GetTileRegion(body,out int lo,out _,out int hi,out _,boost);
                int near=dir>0 ? hi+1 : lo-1, far=left+dir*20;
                int row=floor-3;
                NativeToolsChecks.Tile(near,row,TileID.Stone);
                NativeToolsChecks.Tile(far,row-20,TileID.Stone);
                owner.Bottom=new Vector2((near+dir*4)*16+8,(row-2)*16);
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,far,row-20,200,160);
                Call(host,"AcceptRedPointer",false,true,near,row,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                bool requested=false;
                int ticks=0;
                while (GetOptional(actor,"TaskWork")!=null && ticks++<1200)
                {
                    long inspected=(long)Get(order,"Inspected");
                    Tick();
                    if (!requested && GetOptional(job,"Current") is object task &&
                        GetOptional(task,"State") is object state && GetOptional(state,"Work") is object active)
                    {
                        Require(((Point)Get(active,"Point")).X==far &&
                            !body.IsInTileInteractionRange(near,row,reach,boost),"the next column starts outside native reach");
                        ConstructionRetreat(crew,actor,body,state,active,dir);
                        Call(crew,"CheckAdjacentReach",task,state,active,null);
                        var trip=Get(actor,"TaskTravel");
                        var anchor=Get(Get(trip,"Destination"),"StandAnchor");
                        float slack=(float)Call(anchor,"TravelSpacing",body,Get(trip,"Feet"));
                        Require(slack<2 && ((Point)Get(Get(state,"Work"),"Point")).X==near,
                            "the new hand column needs tighter approach than the ordinary eight pixels");
                        requested=true;
                    }
                    Require((long)Get(order,"Inspected")-inspected<=96,"adjacent opportunity shares the red inspection allowance");
                }
                Require(requested && !Main.tile[near,row].active() && Main.tile[far,row-20].active() &&
                    GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null && following(),
                    "ordinary native mining removes the adjacent tile only");
                var region=((RedRegionMap)Get(host,"redMap")).At(far,row-20);
                Require(region!=null && (bool)Call(host,"RetireRedRegion",region),"retire the remaining far target");
            }

            void Boundary()
            {
                // Only the common site boundary is under test. No movement
                // or world access is granted by these candidate decisions.
                var bounds=new Rectangle(95,94,11,10);
                var inside=new Vector2(100*16+8,103*16);
                var outside=body.Bottom;
                for (int i=94;i<=106;i++)
                {
                    NativeToolsChecks.Tile(i,93,TileID.Stone);
                    NativeToolsChecks.Tile(i,104,TileID.Stone);
                }
                for (int j=94;j<104;j++)
                {
                    NativeToolsChecks.Tile(94,j,TileID.Stone);
                    NativeToolsChecks.Tile(106,j,TileID.Stone);
                }
                var type=crew.GetType().GetNestedType("WorkBoundary",BindingFlags.NonPublic);
                var orderType=crew.GetType().GetNestedType("ConstructionOrder",BindingFlags.NonPublic);
                // A failed platform approach can only cover the
                // continuous, dry, level part. A clear shoulder is
                // different from one more traversable support.
                var blocked=crew.GetType().GetNestedType("BlockedApproach",BindingFlags.NonPublic);
                var inspect=blocked.GetMethod("WalkColumn",BindingFlags.Static|BindingFlags.NonPublic);
                var grid=crew.GetType().Assembly.GetType(crew.GetType().Namespace+".CompanionRouteGrid");
                byte Kind(string name) => (byte)grid.GetField(name,BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue();
                byte platforms=Kind("Platform");
                var check=Activator.CreateInstance(orderType,true);
                byte Column(int i) => (byte)inspect.Invoke(null,new object[]{check,i,89,3,platforms});
                for (int i=95;i<=99;i++)
                    for (int j=86;j<=89;j++) Main.tile[i,j]=new Tile();
                NativeToolsChecks.Tile(95,89,TileID.Platforms);
                NativeToolsChecks.Tile(96,89,TileID.Platforms);
                NativeToolsChecks.Tile(98,89,TileID.Stone);
                Main.tile[99,88].liquid=255;
                Require(Column(95)==platforms && Column(96)==platforms && Column(97)==Kind("Air") &&
                    Column(98)==0 && Column(99)==0 && (long)Get(check,"Inspected")==15,
                    "two equal platform columns stop at an edge, changed support or liquid");
                Require(Column(95)==0 && (long)Get(check,"Inspected")==16,
                    "a truncated clearance check never joins another stand");
                object Probe()
                {
                    var survey=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,
                        null,new object[]{bounds},null);
                    var order=Activator.CreateInstance(orderType,true);
                    Call(survey,"Begin",actor,inside);
                    int turns=0;
                    while ((bool)Get(survey,"Pending"))
                    {
                        long previous=(long)Get(order,"Inspected");
                        Call(survey,"Read",order,actor);
                        long reads=(long)Get(order,"Inspected")-previous;
                        Require(++turns<=3 && reads>0 && reads<=16,"bounded site rim prefix");
                        if (reads==16) Require(!(bool)Call(order,"Inspect"),"no second page allowance in the same tick");
                        Set(order,"scanFrame",unchecked(Main.GameUpdateCount-1u));
                    }
                    Require((long)Get(order,"Inspected")<=42,"no interior scan");
                    return survey;
                }
                Main.tile[100,93].ClearEverything();
                var tight=Probe();
                Require((bool)Call(tight,"Blocks",actor,inside) && !(bool)Call(tight,"Blocks",actor,outside),
                    "one tile cannot admit the worker, same-side work remains possible");
                var saved=Get(mobility,"Observed");
                try
                {
                    var canWarp=Get(mobility,"Observed");
                    Set(canWarp,"CanUseRod",true);
                    Set(canWarp,"RodSlot",0);
                    Set(mobility,"Observed",canWarp);
                    Require(!(bool)Call(tight,"Blocks",actor,inside),"an available transfer reopens the work position");
                }
                finally { Set(mobility,"Observed",saved); }
                Main.tile[101,93].ClearEverything();
                Require(!(bool)Call(Probe(),"Blocks",actor,inside),"two tiles leave a possible entrance");
                Set(tight,"at",unchecked(Main.GameUpdateCount-300u));
                Require(!(bool)Call(tight,"Blocks",actor,inside) && (bool)Call(tight,"NeedsRead",actor),
                    "stale proof cannot reject a changed entrance, refresh before the next trip");
                var recheck=Activator.CreateInstance(orderType,true);
                for (int i=0;i<3 && (bool)Get(tight,"Pending");i++)
                {
                    Set(recheck,"scanFrame",unchecked(Main.GameUpdateCount-1u));
                    Call(tight,"Read",recheck,actor);
                }
                Require(!(bool)Get(tight,"Pending") && !(bool)Call(tight,"Blocks",actor,inside),
                    "same survey reopens both sides after the gap widens");
                NativeToolsChecks.Tile(101,93,TileID.Stone);
                Main.tile[101,93].actuator(true);
                Require(!(bool)Call(Probe(),"Blocks",actor,inside),"a changeable rim cannot seal the site");
                Console.WriteLine("PASS construction rim narrow opening, other side, transfer, wider opening and actuator");
            }

            // A controlled forecast pair before dispatch. The same velocity
            // needs a key to reach the lip, but can coast once over the ledge.
            void LandingChoice(int row)
            {
                var initial=Get(nav,"probe");
                int old=(int)Get(nav,"OverheadSteps");
                var supported=Get(nav,"supported");
                var position=body.position;
                var velocity=body.velocity;
                try
                {
                    Set(nav,"supported",false);
                    var target=new Vector2(left*16+8,row*16);
                    var state=Get(mobility,"Observed");
                    body.Bottom=target-new Vector2(23,14);
                    body.velocity=new Vector2(1.2f,3f);
                    object Axis(bool release) => Call(nav,"LandingInput",body,state,target,release);
                    var miss=Axis(true);
                    var move=Axis(false);
                    body.Bottom+=new Vector2(16,0);
                    var coast=Axis(true);
                    int used=(int)Get(nav,"OverheadSteps")-old;
                    Console.WriteLine($"COMPANION hold missing={miss==null} steer={move} coast={coast} steps={used}");
                    Require(miss==null && (int?)move==1 && (int?)coast==0 && used>0 && used<=3*120,
                        "release must reach a safe landing and stop");
                    var full=Get(nav,"probe");
                    Set(full,"OverheadSteps",512);
                    Set(nav,"probe",full);
                    Require(Axis(true)==null && (int)Get(nav,"OverheadSteps")==512,
                        "exhausted budget grants no release");
                }
                finally
                {
                    Set(nav,"probe",initial);
                    Set(nav,"supported",supported);
                    body.position=position;
                    body.velocity=velocity;
                }
            }

            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
            }
        }
    }
}
