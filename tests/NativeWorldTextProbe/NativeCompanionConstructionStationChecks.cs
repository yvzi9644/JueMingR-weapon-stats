using System;
using System.Linq;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Compare actual batches after travelling. Bulk work at the initial
        // position must not hide one-stop-per-tile behaviour at its edge.
        private static void ConstructionStations(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            void Run(string label,bool hover=false,bool column=false,bool wall=false,bool sparse=false,bool boundary=false)
            {
                if (body.mount.Active) body.mount.Dismount(body);
                Call(host,"ClearProjection");
                int floor=column ? 115 : hover ? 110 : 86;
                int row=column ? 93 : hover ? 92 : 85;
                int start=column ? 82 : wall ? 66 : 83;
                int length=column ? 15 : wall ? 42 : sparse ? 2 : 25;
                Point At(int i) => sparse ? i==0 ? new Point(82,92) : new Point(boundary ? 60 : 112,91) :
                    new Point(start+(column ? 0 : i),row+(column ? i : 0));
                for (int x=42;x<155;x++)
                for (int y=45;y<119;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y>=floor) NativeToolsChecks.Tile(x,y,TileID.Dirt);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                body.inventory[0].SetDefaults(wall ? ItemID.StoneWall : ItemID.SolarFlarePickaxe);
                if (wall) body.inventory[0].stack=500;
                body.armor[3]=new Item();
                body.armor[4]=new Item();
                body.miscEquips[3]=new Item(hover ? ItemID.WitchBroom : 0);
                body.miscEquips[4]=new Item();
                owner.Bottom=new Vector2((sparse ? 68 : 65)*16,(sparse ? 90 : 86)*16);
                other.Bottom=new Vector2(58*16,86*16);
                body.Bottom=new Vector2(72.5f*16,86*16);
                foreach (var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                if (hover) body.mount.SetMount(MountID.WitchBroom,body);
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                if (wall)
                {
                    var cells=Enumerable.Range(0,length).Select(x=>new CaptureCell{
                        X=x,Y=0,Layers=CaptureLayer.Wall,WallType=WallID.Stone }).ToArray();
                    Place(context,host,input,Asset(host,cells),start,row);
                }
                else
                {
                    for (int i=0;i<length;i++) NativeToolsChecks.Tile(At(i).X,At(i).Y,TileID.Dirt);
                    Call(host,"ToggleRed");
                    // Two 48-cell rows put the remote block at inspection
                    // 96, with no budget left for even the first local cell.
                    Call(host,"AcceptRedPointer",true,false,boundary ? 60 : sparse ? 70 : 63,boundary ? 90 : hover ? 84 : 83,200,160);
                    Call(host,"AcceptRedPointer",false,true,boundary ? 107 : At(length-1).X,sparse ? 92 : At(length-1).Y,200,160);
                    Call(host,"CommitRed");
                }
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int done=0, trips=0, longest=0, afterMove=0, steps=0;
                object previous=null;
                while (++steps<=2000 && GetOptional(actor,"TaskWork")!=null)
                {
                    long read=(long)Get(order,"Inspected");
                    Step(context,input);
                    var trip=GetOptional(actor,"TaskTravel");
                    if (trip!=previous && trip!=null && !(bool)Get(trip,"LocalHold"))
                    {
                        trips++;
                        afterMove=0;
                    }
                    previous=trip;
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    int now=0;
                    for (int i=0;i<length;i++)
                    {
                        var tile=Main.tile[At(i).X,At(i).Y];
                        if (wall ? tile.wall==WallID.Stone : !tile.active()) now++;
                    }
                    if (sparse && done==0 && now==1)
                        Require(trips==0 && !Main.tile[82,92].active(),"finish the reachable cell before the remote trip");
                    if (trips>0) longest=Math.Max(longest,afterMove+=now-done);
                    done=now;
                    Require((long)Get(order,"Inspected")-read<=96,"bounded station and stroke discovery");
                }
                Console.WriteLine($"STATION {label} done={done}/{length} trips={trips} batch={longest} steps={steps} stock={body.inventory[0].stack} state={Get(job,"State")} gaps={Get(order,"Gaps")} feet={body.Bottom}");
                Require(done==length && (string)Get(job,"State")=="succeeded" && following() &&
                    (!wall || body.inventory[0].stack==500-length),"finish "+label+" with native material use");
                Require(sparse || trips>0 && trips*2<length && longest>=4,"continuous work after moving "+label);
            }
            // Retain every native drop and pickup during the station runs.
            // Their excavated dirt must not supply the next fixture's map.
            var drops=Main.item;
            try
            {
                Main.item=Enumerable.Range(0,drops.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
                Run("ground");
                Run("hover",hover:true);
                Run("column",hover:true,column:true);
                Run("sparse",hover:true,sparse:true);
                Run("boundary",hover:true,sparse:true,boundary:true);
                Run("wall",wall:true);
                ConstructionStock(context,host,input,actor,owner,body,other,dispatch,following);
            }
            finally
            {
                Main.item=drops;
            }
            Call(host,"ClearProjection");
        }
    }
}
