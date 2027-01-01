using System;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // A first grounded query can still find a useful full jump plus
        // native step-up. The same lip with the worker beneath it blocks
        // that jump. Neither a hanging goal nor a stalled jump loses the hook.
        private static void CheckLipJump(Player body, object nav, object mobility)
        {
            var start = body.Bottom;
            var velocity = body.velocity;
            int x = (int)(start.X / 16f), floor = (int)(start.Y / 16f);
            var ledge = Main.tile[x - 1, floor - 7];
            var other = Main.tile[x, floor - 7];
            var high = Main.tile[x - 1, floor - 8];
            try
            {
                Main.tile[x - 1, floor - 7] = new Tile();
                NativeToolsChecks.Tile(x - 1, floor - 7, TileID.Stone);
                body.velocity = new Vector2(0f, 1.5f);
                body.Bottom = new Vector2(x * 16 + 25, start.Y);
                Require(Hook(default) && Hook(Reach(), stalled: true) && Hook(Reach(), hanging: true),
                    "travel without work, retry and hook-only receiver still retain the grapple");
                Require(!Hook(Reach()), "ordinary full jump reaches the work and steps onto the intended lip before retreating for a hook");
                // Recheck both directions with a damaging ledge in place.
                foreach (int side in new[] { 1, -1 })
                {
                    int edge = side > 0 ? x - 1 : x;
                    Main.tile[x - 1, floor - 7] = new Tile();
                    Main.tile[x, floor - 7] = new Tile();
                    body.Bottom = new Vector2(x * 16 + side * 25, start.Y);
                    NativeToolsChecks.Tile(edge, floor - 7, TileID.Stone);
                    Require(!Hook(Reach()), "a clear lip permits a direct jump in either direction");
                    Main.tile[edge, floor - 7].type = TileID.Spikes;
                    Require(Hook(Reach()), "side contact with a spike must not promote the direct jump");
                }
                Main.tile[x, floor - 7] = new Tile();
                NativeToolsChecks.Tile(x - 1, floor - 7, TileID.Stone);
                body.Bottom = new Vector2(x * 16 + 1, start.Y);
                Require(Hook(Reach()), "the same lip directly overhead prevents the ordinary jump");
                Main.tile[x - 1, floor - 7] = new Tile();
                Main.tile[x - 1, floor - 8] = new Tile();
                NativeToolsChecks.Tile(x - 1, floor - 8, TileID.Stone);
                body.Bottom = new Vector2(x * 16 + 25, start.Y);
                Require(Hook(Reach(), height: 8), "a higher lip still has a grapple approach");
            }
            finally
            {
                Main.tile[x - 1, floor - 7] = ledge;
                Main.tile[x, floor - 7] = other;
                Main.tile[x - 1, floor - 8] = high;
                body.Bottom = start;
                body.velocity = velocity;
            }

            Rectangle Reach() => new Rectangle((x - 7) * 16, (floor - 15) * 16, 11 * 16, 9 * 16);

            bool Hook(Rectangle reach, bool stalled = false, bool hanging = false, int height = 7)
            {
                var probe = Activator.CreateInstance(Get(nav, "probe").GetType());
                var leg = Get(probe, "leg");
                var goal = new Vector2(x * 16, (floor - height) * 16);
                Set(leg, "lastGoal", goal);
                Set(leg, "supported", true);
                Set(leg, "NoProgressFrames", stalled ? 1 : 0);
                Set(leg, "hanging", hanging);
                if (hanging) Set(leg, "anchor", new Point(x - 1, floor - height));
                Set(probe, "leg", leg);
                bool hook = (bool)Call(probe, "TryPlanOverhead", body, mobility, goal.X - body.Bottom.X, height * 16f, reach);
                Require((int)Get(probe, "AgilityCells") <= 1024 && (int)Get(probe, "OverheadSteps") <= 512, "grapple and ordinary jump share the existing forecast budget");
                return hook;
            }
        }

        // Only upper walls are missing. A matched lower corner keeps
        // the distant worker inside the blueprint without a recall.
        private static void ConstructionEdge(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int x=100, top=80, floor=top+9, span=25;
            var crew=Get(context,"Companions");
            var zones=AccessTools.Field(crew.GetType().Assembly.GetType(
                "JueMingR.TerrariaHost.Companions.CompanionZones",true),"current");
            var original=zones.GetValue(null);
            var terrain=Main.tile;
            var inventory=(Item[])body.inventory.Clone();
            var wings=body.armor[3];
            var boots=body.armor[4];
            var mount=body.miscEquips[3];
            var hook=body.miscEquips[4];
            try
            {
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                body.armor[3]=new Item(); body.armor[4]=new Item();
                body.miscEquips[3]=new Item(); body.miscEquips[4]=new Item();
                Run(-1,true);
                Run(1,false,lateral:true);
                Run(1,false,lateral:true,neighbours:true);
            }
            finally
            {
                zones.SetValue(null,original);
                Main.tile=terrain;
                Array.Copy(inventory,body.inventory,inventory.Length);
                body.armor[3]=wings; body.armor[4]=boots;
                body.miscEquips[3]=mount; body.miscEquips[4]=hook;
            }

            // This upper block is only just in range at the apex. A first
            // placement needs room for the next course. A selected launch
            // must still receive the exact same jump it was priced for.
            void CheckLaunch(Vector2 pad)
            {
                object New(string name) => Activator.CreateInstance(AccessTools.Inner(crew.GetType(),name),true);
                var state=New("BlueprintWork");
                var work=New("WorldUse");
                const int row=floor-12;
                Set(state,"Order",New("ConstructionOrder"));
                Set(state,"Work",work);
                Set(work,"Selected",new Item(ItemID.WoodPlatform));
                Set(work,"Operation","place_tile");
                Set(work,"Point",new Point(x,row));
                var area=New("ArrivalSearch");
                Set(area,"X",x);
                Set(area,"Y",row);
                Set(area,"VerticalRadius",6);
                Set(area,"HorizontalRadius",5);
                var support=Main.tile[x+1,row];
                var saved=body.Bottom;
                var velocity=body.velocity;
                try
                {
                    Main.tile[x+1,row]=new Tile();
                    NativeToolsChecks.Tile(x+1,row,TileID.Stone);
                    body.Bottom=pad;
                    body.velocity=Vector2.Zero;
                    bool Offer() => (bool)Call(crew,"TryAirWork",actor,state,work,area);
                    Require(!Offer() && GetOptional(actor,"TaskTravel")==null,
                        "do not replace the first approach with a marginal placement");
                    Require((bool)Call(crew,"EdgeAirWork",actor,state,area,pad),
                        "a surveyed launch can still use the last reach pixels");
                    // Three rows of reach and two pixels inside the native upper edge.
                    var goal=new Vector2(pad.X,(row+4)*16+body.height-2);
                    bool LastJump() => (bool)Call(crew,"OfferAirWork",actor,state,work,area,true);
                    Require(LastJump() && (Vector2)Get(Get(actor,"TaskTravel"),"Feet")==goal,
                        "the final jump can use an otherwise unreachable upper hand");
                    Call(crew,"SetTaskTravel",actor,null);
                    Require(!LastJump(),"a failed final jump cannot be reissued");

                    int column=(int)pad.X/16;
                    var landing=Main.tile[column,floor];
                    float Level() => (float)Call(crew,"RisingHandLevel",actor,work,area,body.Bottom.Y,false);
                    try
                    {
                        body.Bottom=pad-new Vector2(0,8);
                        body.velocity.Y=4;
                        Require(Level()==(row+4)*16,"keep the regular approach when about to land");
                        Main.tile[column,floor]=new Tile { liquid=255 };
                        Main.tile[column,floor].lava(true);
                        Require(Level()==goal.Y,"use the nearer hand during a descent over lava");
                        body.velocity.Y=-4;
                        Require(Level()==(row+4)*16,"do not shorten a rising approach");
                    }
                    finally
                    {
                        Main.tile[column,floor]=landing;
                        body.Bottom=pad;
                        body.velocity=Vector2.Zero;
                    }
                    Set(area,"Takeoff",pad);
                    Require(Offer() && (Vector2)Get(Get(actor,"TaskTravel"),"Feet")==goal,
                        "the selected launch and its actual jump must agree");
                }
                finally
                {
                    Call(crew,"SetTaskTravel",actor,null);
                    Main.tile[x+1,row]=support;
                    body.Bottom=saved;
                    body.velocity=velocity;
                }
            }

            void Run(int side,bool obstruct,bool lateral=false,bool neighbours=false)
            {
                int drop=neighbours ? 2 : 1;
                Main.tile=(Tile[,])terrain.Clone();
                for (int i=55;i<=145;i++)
                for (int j=60;j<=108;j++)
                {
                    Main.tile[i,j]=new Tile();
                    // A step up at the far end. Keep just one launch pad,
                    // either under the wall or three columns beyond it.
                    int offset=side*(i-x);
                    bool lower=offset>=5 || (lateral ? i==x : offset<=-3);
                    if (j==floor+(lower ? drop : 0) && !(lateral && offset==span+2))
                        NativeToolsChecks.Tile(i,j,TileID.Stone);
                }
                for (int i=0;i<body.inventory.Length;i++) body.inventory[i]=new Item();
                var stock=body.inventory[12];
                stock.SetDefaults(ItemID.StoneWall);
                stock.stack=1;
                ushort wall=(ushort)stock.createWall;
                int start=x+side*span;
                Main.tile[x+1,top].wall=Main.tile[start,floor-1].wall=wall;
                owner.Bottom=new Vector2((x+side*2.5f)*16,floor*16);
                other.Bottom=new Vector2((x+side*3.5f)*16,floor*16);
                body.Bottom=new Vector2((start+.5f)*16,(floor+drop)*16);
                foreach (var player in new[]{owner,body,other})
                {
                    player.velocity=Vector2.Zero;
                    if (neighbours)
                    {
                        player.jump=0;
                        player.controlJump=player.controlLeft=player.controlRight=false;
                        player.releaseJump=true;
                    }
                    player.fallStart=player.fallStart2=(int)(player.position.Y/16);
                }
                Call(Get(Get(actor,"Behavior"),"Navigator"),"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                Call(host,"ClearProjection");
                // Extending the far edge by one matched cell makes the
                // lateral pad the preferred bank. It fails the standing
                // range check but is still a legal launch.
                int left=Math.Min(x,start)-(lateral ? 1 : 0);
                var cells=new System.Collections.Generic.List<CaptureCell>
                {
                    new CaptureCell { X=x-left,Layers=CaptureLayer.Wall,WallType=wall },
                    new CaptureCell { X=start-left,Y=floor-top-1,Layers=CaptureLayer.Wall,WallType=wall }
                };
                if (lateral)
                {
                    Main.tile[left,floor-1].wall=wall;
                    cells.Add(new CaptureCell { Y=floor-top-1,Layers=CaptureLayer.Wall,WallType=wall });
                }
                // Two nearer walls have support but no usable takeoff.
                // The third has a different bank in the same high row.
                if (neighbours)
                    for (int i=x+8;i<=x+9;i++)
                    {
                        Main.tile[i,top-1].wall=wall;
                        cells.Add(new CaptureCell { X=i-left,Layers=CaptureLayer.Wall,WallType=wall });
                    }
                Place(context,host,input,Asset(host,cells.ToArray()),left,top);
                if (obstruct)
                {
                    NativeCompanionVerticalFollowChecks.PublishZone(crew,x-4,floor-2,x+4,floor-1,"Move",(bool)Get(original,"ForbidBuild"));
                    Check(true);
                    zones.SetValue(null,original);
                }
                Check(false);

                // Probe the same live wall order at the very edge of
                // horizontal reach. Restore the pose and floor before the
                // next native input so this cannot help the high launch.
                void CheckBraking(object state)
                {
                    var work=Get(state,"Work");
                    var position=body.position;
                    var velocity=body.velocity;
                    int bank=x+side*6;
                    int row=top+2;
                    var first=Main.tile[bank,row];
                    var last=Main.tile[bank+1,row];
                    bool Coasts() => (bool)Call(crew,"BrakingIntoReach",actor,state,work);
                    try
                    {
                        // A 20 px body is 1.65 px short. Ground drag at
                        // this approach speed leaves 1.776 px of travel.
                        body.Bottom=new Vector2((x+.5f)*16+side*(6*16+3.65f),row*16);
                        body.velocity=new Vector2(-side*.944f,0);
                        Require(!Coasts(),"unsupported drift cannot finish a ground approach");
                        Main.tile[bank,row]=new Tile();
                        Main.tile[bank+1,row]=new Tile();
                        NativeToolsChecks.Tile(bank,row,TileID.Stone);
                        NativeToolsChecks.Tile(bank+1,row,TileID.Stone);
                        Require(Coasts(),"native braking carries the worker into reach from the bank");
                        body.velocity.X *= -1;
                        Require(!Coasts(),"drift away from the work must not delay replanning");
                        body.velocity.X *= -1;
                        int edge=bank-side;
                        NativeCompanionVerticalFollowChecks.PublishZone(crew,edge,row-2,edge,row-1,"Move",(bool)Get(original,"ForbidBuild"));
                        Require(!Coasts(),"a restricted final pixel is not an available stance");
                    }
                    finally
                    {
                        zones.SetValue(null,original);
                        Main.tile[bank,row]=first;
                        Main.tile[bank+1,row]=last;
                        body.position=position;
                        body.velocity=velocity;
                    }
                }

                void Check(bool blocked)
                {
                    var order=dispatch();
                    var job=Get(actor,"TaskWork");
                    Require(!(bool)Get(order,"Recalling") && Main.tile[x,top].wall==0 && stock.stack==1,
                        "same unbuilt wall and single debit available without teleport");
                    int ticks=0,uses=0,empty=0;
                    bool offered=false,jumped=false;
                    long peak=0;
                    var pad=new Vector2((x+.5f-(lateral ? 3*side : 0))*16,floor*16);
                    while (GetOptional(actor,"TaskWork")!=null && ++ticks<=480)
                    {
                        var before=body.Bottom;
                        long inspected=(long)Get(order,"Inspected");
                        Step(context,input);
                        var trip=GetOptional(actor,"TaskTravel");
                        if (neighbours && !offered && GetOptional(job,"Current") is object current &&
                            GetOptional(Get(current,"State"),"Work") is object work)
                        {
                            int col=((Point)Get(work,"Point")).X-x;
                            if (col==8 || col==9)
                            {
                                Require(trip==null,"no station offered during the two empty surveys");
                                empty|=1<<(col-8);
                            }
                        }
                        if (!offered && trip!=null && (Vector2)Get(trip,"Feet")==pad)
                        {
                            offered=true;
                            // Re-enter the same selection before the first
                            // movement. The sole pad is already in use.
                            var state=Get(Get(job,"Current"),"State");
                            CheckBraking(state);
                            var area=Get(Get(state,"Work"),"Arrival");
                            Require(!blocked && (Vector2)Get(area,"Takeoff")==pad &&
                                (!lateral || (Point)Get(area,"PreferredFooting")==pad.ToTileCoordinates()) &&
                                !(bool)Call(crew,"ApproachTakeoff",actor,state,area) && ReferenceEquals(trip,Get(actor,"TaskTravel")),
                                "a repeated offer cannot reissue the launch");
                        }
                        // The higher step may itself require a native
                        // jump before the worker reaches the takeoff.
                        if (body.velocity.Y<0 && (trip!=null && (bool)Get(trip,"AirWork") ||
                            neighbours && offered && body.jump>0)) jumped=true;
                        var hand=GetOptional(actor,"TaskWorldHand");
                        body.Update(body.whoAmI);
                        other.Update(other.whoAmI);
                        peak=Math.Max(peak,(long)Get(order,"Inspected")-inspected);
                        Require(!body.dead && Vector2.Distance(before,body.Bottom)<32 && peak<=16,
                            "bounded local planning with native movement only");
                        if (hand==null || !(bool)Get(hand,"Submitted") ||
                            (uint)Get(hand,"NativeAt")!=Main.GameUpdateCount) continue;
                        uses++;
                        Require(!blocked && offered && jumped && before.Y<floor*16 &&
                            (Point)Get(hand,"Point")==new Point(x,top) && Main.tile[x,top].wall==wall && stock.IsAir,
                            "the native airborne hand places the target wall and spends its only item");
                    }
                    Console.WriteLine($"COMPANION edge side={side} neighbours={neighbours} empty={empty} blocked={blocked} ticks={ticks} offered={offered} jump={jumped} uses={uses} peak={peak} state={Get(job,"State")}");
                    Require(peak>0 && GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskTravel")==null &&
                        GetOptional(actor,"TaskWorldHand")==null && following() && Main.tile[start,floor-1].wall==wall &&
                        (blocked ? !offered && !jumped && uses==0 && Main.tile[x,top].wall==0 && stock.stack==1 &&
                            (string)Get(job,"State")=="partial" :
                            uses==1 && Main.tile[x,top].wall==wall && stock.IsAir && (neighbours ?
                                empty==3 && Main.tile[x+8,top].wall==0 && Main.tile[x+9,top].wall==0 &&
                                (string)Get(job,"State")=="partial" : (string)Get(job,"State")=="succeeded")),
                        "respect the blocked launch and complete when open, releasing the order");
                    if (!blocked && !neighbours) CheckLaunch(pad);
                }
            }
        }
    }
}
