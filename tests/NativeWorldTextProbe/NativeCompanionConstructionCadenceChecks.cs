using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void ConstructionCadence(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch)
        {
            const int left=52, floor=55, count=5;
            var stand=new Vector2((left-1.25f)*16,floor*16);
            var points=Enumerable.Range(0,count).Select(i=>new Point(left+i,floor-1)).ToArray();
            var types=new[]{ItemID.DirtBlock,ItemID.WoodWall,ItemID.WoodPlatform};
            int[] Measure(int type,bool automatic,bool builder,int accessory)
            {
                Call(host,"ClearProjection");
                bool wall=type==ItemID.WoodWall;
                ushort tile=type==ItemID.WoodPlatform ? TileID.Platforms : TileID.Dirt;
                for(int x=42;x<68;x++)
                for(int y=46;y<=floor;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if(y==floor) NativeToolsChecks.Tile(x,y,TileID.Stone);
                }
                var player=automatic ? body : owner;
                var previous=player.armor[3];
                player.armor[3]=new Item(accessory);
                int selection=body.selectedItem;
                owner.Bottom=automatic ? stand-new Vector2(22,0) : stand;
                body.Bottom=automatic ? stand : stand-new Vector2(22,0);
                other.Bottom=stand-new Vector2(70,0);
                foreach(var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16f);
                }
                foreach(var item in player.inventory)
                    if(types.Contains((short)item.type)) item.TurnToAir();
                player.inventory[12].SetDefaults(type);
                player.inventory[12].stack=64;
                player.ClearBuff(BuffID.Builder);
                if(builder) player.AddBuff(BuffID.Builder,36000);
                if(automatic)
                {
                    var cells=points.Select(p=>new CaptureCell { X=p.X-left, Layers=wall ? CaptureLayer.Wall : CaptureLayer.Tile,
                        TileType=wall ? (ushort)0 : tile, WallType=wall ? WallID.Wood : (ushort)0 }).ToArray();
                    Place(context,host,input,Asset(host,cells),left,floor-1);
                    dispatch();
                }
                else { owner.selectedItemState.Select(12); Step(context,input); }
                bool Present(Point p)=>wall ? Main.tile[p.X,p.Y].wall==WallID.Wood :
                    Main.tile[p.X,p.Y].active() && Main.tile[p.X,p.Y].type==tile;
                var events=new List<int>();
                bool Working()=>automatic && GetOptional(actor,"TaskWork")!=null;
                int catalogWait=0;
                for(int frame=0;frame<1200 && (automatic ? Working() : events.Count<count);frame++)
                {
                    if(automatic)
                    {
                        if(events.Count==0 && GetOptional(host,"MaterialCatalog")==null) catalogWait++;
                        Step(context,input);
                        body.Update(body.whoAmI);
                        other.Update(other.whoAmI);
                    }
                    else
                    {
                        var next=points.First(p=>!Present(p));
                        NativeToolExecutionChecks.Sample(context,input,new Vector2(next.X*16+8,next.Y*16+8),true);
                        NativeQuickItemChecks.BeginWorldStep();
                        owner.Update(0);
                        Call(context,"UpdateRuntime");
                        NativeToolExecutionChecks.Outer(context,input,1);
                    }
                    int done=points.Count(Present);
                    Require(64-player.inventory[12].stack==done && (done==events.Count || done==events.Count+1),
                        "one native placement and one real debit at a time");
                    if(done>events.Count) events.Add(frame);
                }
                Console.WriteLine($"COMPANION cadence item={type} ai={automatic} builder={builder} accessory={accessory} catalogWait={catalogWait} times={string.Join(",",events)} feet={player.Bottom}");
                Require(events.Count==count && player.Bottom==stand && !Working() &&
                    body.selectedItem==selection && GetOptional(actor,"TaskWorldHand")==null,
                    "all targets from one stand and no retained placement hand");
                player.ClearBuff(BuffID.Builder);
                player.armor[3]=previous;
                if(!automatic)
                {
                    for(int i=0;i<22;i++) Step(context,input);
                    owner.selectedItemState.Select(0);
                    Step(context,input);
                }
                return events.Select(t=>t-events[0]).ToArray();
            }
            foreach(int type in types)
            {
                void Compare(bool builder,int accessory=0)
                {
                    var manual=Measure(type,false,builder,accessory);
                    var actual=Measure(type,true,builder,accessory);
                    Require(manual.SequenceEqual(actual),"match native held placement cadence across animation boundaries");
                }
                Compare(false);
                Compare(true);
                Compare(false,type==ItemID.WoodWall ? ItemID.PortableCementMixer : ItemID.BrickLayer);
            }
        }
    }
}
