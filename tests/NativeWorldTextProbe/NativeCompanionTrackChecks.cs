using System;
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
        private static void ConstructionTracks(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following)
        {
            const int x = 65, y = 83;
            Call(host,"ClearProjection");
            Call(host,"SetRemoveConflicts",true);
            for (int i=42;i<120;i++) for (int j=56;j<96;j++)
            {
                Main.tile[i,j].ClearEverything();
                if (j>y+2) NativeToolsChecks.Tile(i,j,TileID.Dirt);
            }
            foreach (var p in new[]{owner,other,body})
            {
                p.Bottom=new Vector2((p==owner?x-2:p==other?x-5:x+2)*16,(y+3)*16);
                p.velocity=Vector2.Zero;
                p.fallStart=p.fallStart2=(int)(p.position.Y/16);
            }
            foreach (var item in body.inventory) item.TurnToAir();
            void Supply(int slot,int type,int stack)
            {
                var item=body.inventory[slot]; item.SetDefaults(type);item.stack=stack;
            }
            Supply(10,ItemID.SolarFlarePickaxe,1);
            Supply(11,ItemID.WoodenHammer,1);
            Supply(12,ItemID.MinecartTrack,12);
            Supply(13,ItemID.PressureTrack,4);
            Supply(14,ItemID.BoosterTrack,4);
            var library=(LibraryState)Get(host,"Library");
            void Run(string label, int width, int height, bool replace=false)
            {
                var asset=NativeBlueprintWorldMatchChecks.CaptureCompletionAsset(context,host,input,library,
                    ()=>Step(context,input),x,y,width,height,label);
                var saved=OpenCapturedAppearance(library,asset);
                foreach (var c in saved.Cells) Main.tile[x+c.X,y+c.Y].ClearEverything();
                if (replace) Require(WorldGen.PlaceTile(x,y,TileID.MinecartTrack,true,true,owner.whoAmI,0) &&
                    Main.tile[x,y].frameX==0, "actual ordinary rail in the pressure rail's place");
                Place(context,host,input,asset,x,y);
                dispatch();
                var job=Get(actor,"TaskWork");
                int n=0;
                while (GetOptional(actor,"TaskWork")!=null && n++<4000)
                {
                    Step(context,input);body.Update(body.whoAmI);other.Update(other.whoAmI);
                }
                int correct=saved.Cells.Count(c=>{
                    var t=Main.tile[x+c.X,y+c.Y];
                    return t.active() && t.type==TileID.MinecartTrack && t.frameX==c.FrameX && t.frameY==c.FrameY;
                });
                Console.WriteLine($"COMPANION tracks {label} state={Get(job,"State")} updates={n} correct={correct}/{saved.Cells.Count()} stocks={body.inventory[12].stack},{body.inventory[13].stack},{body.inventory[14].stack}");
                Require(correct==saved.Cells.Count() && (string)Get(job,"State")=="succeeded" &&
                    GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null && following(),
                    "same-body adjustments use the original rail hammer and settle both route slots");
                Until(context,input,()=>Scene(host).Length==0);
            }
            // Only one diagonal background wall supports the isolated booster.
            Main.tile[x+1,y+1].wall=WallID.Wood;
            Require(WorldGen.PlaceTile(x,y,TileID.MinecartTrack,true,true,owner.whoAmI,2) && Main.tile[x,y].frameX==31,"left booster source");
            Run("加速轨",1,1);
            Require(body.inventory[14].stack==3,"one directional rail consumed");
            Main.tile[x,y].ClearEverything();
            Main.tile[x+1,y+1].ClearEverything();
            StructureTrackBody(x+1,y+1,owner);
            Require(Minecart.FrameTrack(x+1,y+1,true,true) && Main.tile[x+1,y+1].frameY>=0,"native source junction");
            Run("双槽分岔",3,3);
            Require(body.inventory[12].stack==3 && body.inventory[13].stack==4 && body.inventory[14].stack==3,
                "nine ordinary bodies, no replacement for a route change");
            for (int i=x;i<x+3;i++) for (int j=y;j<y+3;j++) Main.tile[i,j].ClearEverything();
            Main.tile[x+1,y+1].wall=WallID.Wood;
            Require(WorldGen.PlaceTile(x,y,TileID.MinecartTrack,true,true,owner.whoAmI,1) &&
                Main.tile[x,y].frameX==20, "pressure source");
            Run("压力轨替换普通轨",1,1,true);
            Require(body.inventory[13].stack==3,"one pressure rail consumed");
            foreach (var item in body.inventory) item.TurnToAir();
            Call(host,"SetRemoveConflicts",false);
        }
    }
}
