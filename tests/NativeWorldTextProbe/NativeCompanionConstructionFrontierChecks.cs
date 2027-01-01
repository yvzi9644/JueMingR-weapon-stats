using System;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Seven suspended, supported wall targets share the same empty
        // landing volume. A low, legal wall is still due on this order.
        private static void ConstructionFrontier(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int x=100, floor=93, top=70, count=7;
            var terrain=Main.tile;
            var gear=body.armor;
            var misc=body.miscEquips;
            var inventory=body.inventory;
            try
            {
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                body.armor=gear.Select(i=>new Item()).ToArray();
                body.miscEquips=misc.Select(i=>new Item()).ToArray();
                body.inventory=inventory.Select(i=>new Item()).ToArray();
                var stock=body.inventory[12];
                stock.SetDefaults(ItemID.StoneWall);
                stock.stack=count+1;
                ushort wall=(ushort)stock.createWall;
                Main.tile=(Tile[,])terrain.Clone();
                for (int i=x-25;i<=x+25;i++)
                for (int j=top-14;j<=floor+8;j++)
                {
                    Main.tile[i,j]=new Tile();
                    if (j==floor) NativeToolsChecks.Tile(i,j,TileID.Stone);
                }
                var cells=new CaptureCell[count+1];
                for (int i=0;i<count;i++)
                {
                    Main.tile[x+i,top-1].wall=wall;
                    cells[i]=new CaptureCell { X=i,Layers=CaptureLayer.Wall,WallType=wall };
                }
                cells[count]=new CaptureCell { X=3,Y=floor-top-1,Layers=CaptureLayer.Wall,WallType=wall };
                owner.Bottom=new Vector2((x-.5f)*16,floor*16);
                body.Bottom=new Vector2((x+3.5f)*16,floor*16);
                other.Bottom=new Vector2((x+16.5f)*16,floor*16);
                foreach (var p in new[]{owner,body,other})
                {
                    // The preceding wall can finish in mid-jump. Start
                    // this independent stationary survey on the floor.
                    p.velocity=Vector2.Zero;
                    p.jump=0;
                    p.releaseJump=true;
                    p.controlJump=p.controlLeft=p.controlRight=false;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(Get(Get(actor,"Behavior"),"Navigator"),"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                Call(host,"ClearProjection");
                Place(context,host,input,Asset(host,cells),x,top);
                // Replacing the test tile array retires the old world
                // observer asynchronously. Start with a live one so the
                // stationary survey is eligible throughout this order.
                var memory=Get(Get(context,"Companions"),"SharedWorldMemory");
                Until(context,input,()=> (bool)Get(memory,"Ready"));
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                Require(!(bool)Get(order,"Recalling"),"no recall before shared footing search");
                int ticks=0;
                long checkedFeet=0,reused=0;
                while (GetOptional(actor,"TaskWork")!=null && ++ticks<500)
                {
                    long read=(long)Get(order,"Inspected");
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    Require((long)Get(order,"Inspected")-read<=16 && !body.dead,"bounded blueprint work");
                    if (GetOptional(order,"Floors") is object survey)
                    {
                        long probes=(long)Get(survey,"Probes"),hits=(long)Get(survey,"Reused");
                        Require(probes-checkedFeet<=72 && hits-reused<=512,"one physical and reuse grant per tick");
                        checkedFeet=probes;
                        reused=hits;
                    }
                }
                Console.WriteLine($"COMPANION frontier ticks={ticks} probes={checkedFeet} reused={reused} stock={stock.stack} state={Get(job,"State")}");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskTravel")==null &&
                    GetOptional(actor,"TaskWorldHand")==null && following() && (string)Get(job,"State")=="partial" &&
                    Main.tile[x+3,floor-1].wall==wall && stock.stack==count &&
                    Enumerable.Range(0,count).All(i=>Main.tile[x+i,top].wall==0),"only the reachable wall is installed and paid");
                // The first two searches differ by one column. After
                // these two failures the whole high face can be deferred.
                Require(checkedFeet>0 && reused>0,"overlapping searches reuse empty geometry across wall targets");
                Step(context,input);
                Require((long)Get(Get(order,"Floors"),"Probes")==checkedFeet,"no search after order release");

                // Isolate centre-vs-edge admission from navigation. Both
                // hands require the same support, but the first hand
                // rejects a side contact that the next one can use.
                var crew=Get(context,"Companions");
                CheckLowerCourse(crew,body);
                const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
                object Create(string name) => Activator.CreateInstance(crew.GetType().GetNestedType(name,flags),true);
                var shared=Create("FootingSurvey");
                var baseTile=new Point(x,floor-5);
                NativeToolsChecks.Tile(baseTile.X,baseTile.Y,TileID.Stone);
                for (int i=1;i<=3;i++) NativeToolsChecks.Tile(baseTile.X-1,baseTile.Y-i,TileID.Stone);
                var edge=new Vector2((x+1)*16,baseTile.Y*16);
                for (int hand=0;hand<2;hand++)
                {
                    for (int i=0;i<3 && !(bool)Call(crew,"HasTaskSearchGrant",actor);i++) Step(context,input);
                    Require((bool)Call(crew,"HasTaskSearchGrant",actor),"grant for physical edge check");
                    var area=Create("ArrivalSearch");
                    Set(area,"X",baseTile.X);
                    Set(area,"Y",baseTile.Y);
                    Set(area,"OnlyFooting",baseTile);
                    Call(shared,"Begin",body,area,1);
                    bool offered=false;
                    Func<Vector2,bool> accept=p=>
                    {
                        Require(p==edge,"blocked centre offers only the open edge");
                        offered=true;
                        return hand==1;
                    };
                    object[] args={actor,area,Vector2.Zero,false,accept,true,shared,false};
                    bool found=(bool)crew.GetType().GetMethod("FindTaskFooting",flags).Invoke(crew,args);
                    Require(offered && !(bool)Call(shared,"Empty",baseTile) && (hand==0 ? !found && (bool)args[3] :
                        found && (Vector2)args[2]==edge),"centre and rejected hand cannot erase the next hand's edge");
                }
            }
            finally
            {
                Main.tile=terrain;
                body.armor=gear;
                body.miscEquips=misc;
                body.inventory=inventory;
                Call(host,"ClearProjection");
            }
        }

        // The lower slot has already failed once. A nearby upper solid
        // can move the feet out of its last downward tool row. Keep the
        // opposite route ahead of the seal, but still offer the seal
        // when that alternative is exhausted. No failed slot is woken.
        private static void CheckLowerCourse(object crew,Player body)
        {
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            Type Nested(string name)=>crew.GetType().GetNestedType(name,flags);
            object Create(string name)=>Activator.CreateInstance(Nested(name),true);
            const int width=15, height=9;
            foreach (int side in new[] {-1,1})
            foreach (string reason in new[] {"Stance","Support"})
            foreach (int feet in new[] {5,7})
            foreach (bool occupied in feet==5 ? new[] {false,true} : new[] {false})
            {
                var state=Create("BlueprintWork");
                var order=Create("ConstructionOrder");
                Set(order,"Side",side);
                Set(state,"Order",order);
                Set(state,"X",(int)(body.Center.X/16)-7-(occupied ? 2*side : 0));
                Set(state,"Y",(int)Math.Round(body.Bottom.Y/16)-feet);
                Set(state,"View",new BlueprintProjectionView(new CaptureSummary { Width=width,Height=height },
                    false,BlueprintProjectionMask.Empty));
                CaptureCell Stone(int dx,int y)=>new CaptureCell
                    { X=7+side*dx,Y=y,Layers=CaptureLayer.Tile,TileType=TileID.Stone };
                var cells=new[] {Stone(2,3),Stone(4,3),Stone(1,6),Stone(2,2),Stone(2,4),Stone(1,3),Stone(3,3),
                    new CaptureCell { X=0,Y=0,Layers=CaptureLayer.Wall,WallType=WallID.Stone }};
                Set(state,"Cells",cells);
                var queue=Activator.CreateInstance(Nested("BuildFrontier"),flags,null,new[] { state },null);
                for (int i=2;i<cells.Length;i++)
                    Call(queue,"Claim",cells[i].Y*width+cells[i].X);
                Call(queue,"Defer",cells[2],Enum.Parse(Nested("ConstructionGap"),reason));
                int Next()=>(int)Call(queue,"Take",state,body,5,3);
                int first=reason=="Stance" && feet==5 && !occupied ? 1 : 0;
                Require(Next()==first && Next()==1-first && Next()==-1,
                    "prefer the open route only when the lower hand would be lost, then return the upper job");
            }
            // On a narrow support the centre can be over air. While
            // two closer jobs are tried the worker may step off that lip.
            // The distant hand is retained on this same page.
            var saved=body.Bottom;
            var speed=body.velocity;
            int cx=(int)(saved.X/16),floor=(int)Math.Round(saved.Y/16);
            var support=Main.tile[cx,floor];
            try
            {
                foreach (int side in new[] {-1,1})
                foreach (string variant in new[] {"edge","supported","near","above","stance","reopen"})
                {
                    body.Bottom=new Vector2((cx+.5f-.25f*side)*16,floor*16);
                    body.velocity=Vector2.Zero;
                    Main.tile[cx,floor]=variant=="supported" ? support : new Tile();
                    var state=Create("BlueprintWork");
                    var order=Create("ConstructionOrder");
                    Set(order,"Side",side);
                    Set(state,"Order",order);
                    Set(state,"X",cx-15);
                    Set(state,"Y",floor-(variant=="above" ? 10 : 9));
                    Set(state,"View",new BlueprintProjectionView(new CaptureSummary { Width=31,Height=17 },
                        false,BlueprintProjectionMask.Empty));
                    int column=15+side*(variant=="near" ? 4 : 10);
                    CaptureCell Stone(int x,int y)=>new CaptureCell
                        { X=x,Y=y,Layers=CaptureLayer.Tile,TileType=TileID.Stone };
                    var cells=new[] {Stone(column,9),Stone(15-2*side,7),Stone(15-2*side,6),Stone(column,10),
                        new CaptureCell { X=0,Y=0,Layers=CaptureLayer.Wall,WallType=WallID.Stone }};
                    Set(state,"Cells",cells);
                    var queue=Activator.CreateInstance(Nested("BuildFrontier"),flags,null,new[] { state },null);
                    for (int i=3;i<cells.Length;i++) Call(queue,"Claim",cells[i].Y*31+cells[i].X);
                    Call(queue,"Defer",cells[3],Enum.Parse(Nested("ConstructionGap"),variant=="stance" ? "Stance" : "Route"));
                    int Next()=>(int)Call(queue,"Take",state,body,5,3);
                    int first=Next();
                    Main.tile[cx,floor]=support;
                    // A changed lower cell can prompt another attempt.
                    // Its new refusal must not inherit the former priority.
                    if (variant=="reopen")
                    {
                        int below=10*31+column;
                        Call(queue,"Wake",below);
                        Call(queue,"Claim",below);
                        Call(queue,"Defer",cells[3],Enum.Parse(Nested("ConstructionGap"),"Route"));
                    }
                    bool edge=variant=="edge";
                    bool yielded=edge || variant=="reopen";
                    Require(first==(yielded ? 1 : 0) && Next()==(edge ? 2 : yielded ? 0 : 1) &&
                        Next()==(edge ? 0 : 2) && Next()==-1,
                        $"distant job must return exactly once after the available course, side={side} variant={variant} first={first}");
                }
            }
            finally
            {
                Main.tile[cx,floor]=support;
                body.Bottom=saved;
                body.velocity=speed;
            }
        }
    }
}
