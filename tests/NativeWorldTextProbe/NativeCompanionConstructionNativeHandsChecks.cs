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
        private static void ConstructionNativeHands(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            // Leave the bench in place. The unbuildable sand keeps the order
            // open past the candle's first debit, so a false frame rejection
            // cannot be hidden by automatic retirement of the projection.
            const int x=65, y=85;
            Call(host,"ClearProjection");
            Call(host,"SetSameTypeReplacement",false);
            Call(host,"SetRemoveConflicts",false);
            for (int i=42;i<155;i++)
            for (int j=46;j<=y+8;j++)
            {
                Main.tile[i,j].ClearEverything();
                if (j>y) NativeToolsChecks.Tile(i,j,TileID.Dirt);
            }
            foreach (var p in new[]{owner,other,body})
            {
                p.Bottom=new Vector2((p==owner?x-2:p==other?x-5:x+3)*16,(y+1)*16);
                p.velocity=Vector2.Zero;
                p.fallStart=p.fallStart2=(int)(p.position.Y/16);
            }
            foreach (var item in body.inventory) item.TurnToAir();
            Item Supply(int slot,int type,int stack=1)
            {
                var item=body.inventory[slot];
                item.SetDefaults(type);
                item.stack=stack;
                return item;
            }
            var platform=Supply(12,ItemID.WoodPlatform);
            var torch=Supply(13,ItemID.Torch);
            var candle=Supply(14,ItemID.WaterCandle);
            var sand=Supply(15,ItemID.SandBlock);
            Supply(16,ItemID.PaintRoller);
            var black=Supply(17,ItemID.BlackPaint);
            var glow=Supply(18,ItemID.GlowPaint);
            var gnome=Supply(19,ItemID.GardenGnome);
            var moss=Supply(21,ItemID.GreenMoss);
            var red=Supply(54,ItemID.RedPaint,3);

            for (int i=0;i<2;i++)
            {
                NativeToolsChecks.Tile(x+2+i,y,TileID.WorkBenches);
                Main.tile[x+2+i,y].frameX=(short)(18*i);
                Main.tile[x+2+i,y].frameY=0;
            }
            NativeToolsChecks.Tile(x+2,y-1,TileID.WaterCandle);
            var lamp=Main.tile[x+2,y-1];
            lamp.frameX=lamp.frameY=0;
            Wiring.ToggleCandle(x+2,y-1,lamp,false);
            Require(lamp.frameX==18,"capture the switched-off candle");
            NativeToolsChecks.Tile(x,y,TileID.Platforms);
            NativeToolsChecks.Tile(x,y-1,TileID.Torches);
            Main.tile[x,y].frameX=Main.tile[x,y].frameY=0;
            Main.tile[x,y-1].frameX=Main.tile[x,y-1].frameY=0;
            var wall=Main.tile[x+4,y];
            wall.wall=WallID.Wood;
            wall.wallColor(black.paint);
            wall.fullbrightWall(true);
            for (int j=0;j<2;j++)
            {
                NativeToolsChecks.Tile(x+5,y-1+j,TileID.GardenGnome);
                Main.tile[x+5,y-1+j].frameX=84;
                Main.tile[x+5,y-1+j].frameY=(short)(20*j);
            }
            NativeToolsChecks.Tile(x+6,y,TileID.Sand);
            Main.tile[x+6,y].wall=WallID.Wood;
            NativeToolsChecks.Tile(x+7,y,TileID.GreenMoss);
            var library=(LibraryState)Get(host,"Library");
            var asset=NativeBlueprintWorldMatchChecks.CaptureCompletionAsset(context,host,input,library,
                ()=>Step(context,input),x,y-1,8,2,"施工原版操作");
            lamp.ClearEverything();
            Main.tile[x,y-1].ClearEverything();
            Main.tile[x,y].ClearEverything();
            wall.wallColor(0);
            wall.fullbrightWall(false);
            Main.tile[x+5,y-1].ClearEverything();
            Main.tile[x+5,y].ClearEverything();
            Main.tile[x+6,y].ClearTile();
            Main.tile[x+6,y+1].ClearEverything();
            Main.tile[x+7,y].ClearEverything();
            for (int i=1;i<=2;i++) NativeToolsChecks.Tile(x-i,y-i,TileID.Platforms);
            Require(Player.GetSmartPlatformSlope(x,y)!=0 && WorldGen.BlockBelowMakesSandFall(x+6,y),
                "human smart platform and falling block hazards are present");
            bool mouse=Main.SmartCursorWanted_Mouse, pad=Main.SmartCursorWanted_GamePad;
            int cycle=Player.FlexibleWandCycleOffset, seed=Player.FlexibleWandRandomSeed;
            var target=Player.FlexibleWandLastPosition;
            void Run(string expected)
            {
                dispatch();
                var work=Get(actor,"TaskWork");
                int n=0;
                while (GetOptional(actor,"TaskWork")!=null && n++<1200)
                {
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    Require(Main.SmartCursorWanted_Mouse && Main.SmartCursorWanted_GamePad &&
                        Player.FlexibleWandCycleOffset==cycle && Player.FlexibleWandRandomSeed==seed &&
                        Player.FlexibleWandLastPosition==target &&
                        body.inventory[54]==red && red.stack==3 && body.inventory[17]==black && body.inventory[18]==glow,
                        "native hand returns paint priority and human cursor after each use");
                }
                Console.WriteLine($"COMPANION native hand state={Get(work,"State")} steps={n} platform={platform.stack} torch={torch.stack} lamp={candle.stack} black={black.stack} glow={glow.stack} sand={sand.stack}");
                Require((string)Get(work,"State")==expected && GetOptional(actor,"TaskWork")==null &&
                    GetOptional(actor,"TaskWorldHand")==null && following(),"native hand settlement "+expected);
            }
            try
            {
                Main.SmartCursorWanted_Mouse=Main.SmartCursorWanted_GamePad=true;
                red.favorited=true;
                var projection=Place(context,host,input,asset,x,y-1);
                // The shared owner/companion conflict decision keeps stone
                // as an intermediate without masking an unrelated wall.
                var targetCell=new CaptureCell { Layers=CaptureLayer.Tile|CaptureLayer.Wall,
                    TileType=TileID.GreenMoss,WallType=WallID.Wood };
                var intermediate=new BlueprintWorldMatchSample(true,new CaptureCell {
                    Layers=targetCell.Layers,TileType=TileID.Stone,WallType=WallID.Stone });
                Require((ushort)Call(host,"ReplacementLayers",projection,targetCell,null,intermediate,(ushort)3)==2,
                    "retain only the moss substrate in a two-layer conflict");
                Run("partial");
                Require(red.favorited && black.stack==1 && glow.stack==1 &&
                    wall.wallColor()==0 && !wall.fullbrightWall(),"protected first paint prevents displacement");
                Require(moss.stack==1 && !Main.tile[x+7,y].active(),"no moss attempt against empty space");
                var stone=Supply(20,ItemID.StoneBlock);
                red.favorited=false;
                Run("partial");
                Require(platform.IsAir && torch.IsAir && Main.tile[x,y-1].active() && Main.tile[x,y-1].type==TileID.Torches &&
                    Main.tile[x,y-1].wall==0 && Enumerable.Range(0,3).All(i=>Main.tile[x-i,y-i].active() &&
                    Main.tile[x-i,y-i].type==TileID.Platforms && Main.tile[x-i,y-i].slope()==0),
                    "wall-free platform torch without sloping either outer neighbor or using a hammer");
                Require(candle.IsAir && lamp.active() && lamp.type==TileID.WaterCandle && lamp.frameX==0 &&
                    black.IsAir && glow.IsAir && wall.wallColor()==PaintID.BlackPaint && wall.fullbrightWall(),
                    "default-lit candle identity, exact paint and coating debits");
                Require(sand.stack==1 && !Main.tile[x+6,y].active(),"side attachment cannot authorize unstable sand");
                Require(gnome.IsAir && Main.tile[x+5,y].active() && Main.tile[x+5,y].type==TileID.GardenGnome &&
                    Main.tile[x+5,y].frameX==84,"selected native variant consumes the real held gnome");
                Require(stone.IsAir && moss.IsAir && Main.tile[x+7,y].active() && Main.tile[x+7,y].type==TileID.GreenMoss,
                    "stone and moss consume one stack each in the same cell");
                NativeToolsChecks.Tile(x+6,y+1,TileID.Dirt);
                Run("succeeded");
                Require(sand.IsAir && Main.tile[x+6,y].active() && Main.tile[x+6,y].type==TileID.Sand &&
                    Scene(host).Length==0,"restored support allows one native debit");
            }
            finally
            {
                Main.SmartCursorWanted_Mouse=mouse;
                Main.SmartCursorWanted_GamePad=pad;
            }
        }
    }
}
