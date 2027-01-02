using System;
using System.IO;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Combat;
using JueMingR.Features.Movement;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInstrumentGuideVisualChecks
    {
        internal static void Run(object context, ProbeGraphics graphics, string output)
        {
            var guide=Get(context,"Guide");var world=Get(guide,"World");
            var p=Main.LocalPlayer;var oldItem=p.HeldItem;var position=p.position;var gravity=p.gravDir;
            var view=Main.GameViewMatrix;var camera=Main.screenPosition;
            int w=Main.screenWidth,h=Main.screenHeight,x=Main.mouseX,y=Main.mouseY;
            var tile=Main.tile[40,40];
            NativeQuickItemChecks.Until(()=>{ Call(guide,"Poll");return (bool)Get(guide,"ControlsEnabled"); });
            bool previous=(bool)Get(guide,"DisplayEnabled");
            void Draw()=>Call(world,"Draw",guide);
            Color[] Frame()=>graphics.Pixels(Draw,Main.GameViewMatrix.ZoomMatrix);
            void Image(string name)=>graphics.Image(Path.Combine(output,"instrument-"+name+".png"),Draw,Main.GameViewMatrix.ZoomMatrix);
            bool Cyan(Color c)=>c.R>=130 && c.R<=150 && c.G>=226 && c.B>=246;
            try
            {
                Main.screenWidth=960;Main.screenHeight=640;
                Main.GameViewMatrix=new Terraria.Graphics.SpriteViewMatrix(graphics.GraphicsDevice);
                Main.GameViewMatrix.SetViewportOverride(new Viewport(0,0,960,640));
                Main.GameViewMatrix.Zoom=Vector2.One;
                p.Center=new Vector2(648,648);p.gravDir=1;Main.screenPosition=p.Center-new Vector2(480,320);
                Main.tile[40,40]=new Tile();p.inventory[p.selectedItem]=new Item();
                p.HeldItem.SetDefaults(4673);Main.mouseX=494;Main.mouseY=320;
                Require((bool)Call(guide,"SetEnabled",true),"local guide available");
                var near=Frame();
                Require((string)Get(world,"previewCaption")=="底鼓 · 请站在鼓组上" && near.Count(Cyan)>100,
                    "missing drum set still previews the innermost ring");
                Main.mouseX=624;
                var outer=Frame();
                Require((string)Get(world,"previewCaption")=="小鼓 · 请站在鼓组上" && outer.Count(Cyan)>near.Count(Cyan)+400,
                    "crossing into ring five updates the name, warning and cyan circumference together");
                Image("drums-warning");
                Main.tile[40,40].type=486;Frame();
                Require((string)Get(world,"previewCaption")=="预览  小鼓","standing on the drum set removes the warning");
                var texture=(Texture2D)Get(world,"sector");
                int builds=(int)Get(world,"AtlasBuilds"),text=(int)Get(world,"TextBuilds");
                for(int i=0;i<4;i++)Frame();
                Require(builds==(int)Get(world,"AtlasBuilds") && text==(int)Get(world,"TextBuilds"),"stable instrument reuses sectors and captions");
                p.gravDir=-1;Main.GameViewMatrix.Zoom=new Vector2(2);Main.mouseX=552;
                Require(Frame().Any(Cyan) && (string)Get(world,"previewCaption")=="预览  小鼓" && builds==(int)Get(world,"AtlasBuilds"),
                    "same projected mouse radius after zoom and inverse gravity preserves drum band and texture");
                p.gravDir=1;Main.GameViewMatrix.Zoom=Vector2.One;
                Main.mouseX=615;Main.mouseY=250;
                foreach(int type in new[]{508,507,1305,4057,4372,494,4715})
                {
                    p.HeldItem.SetDefaults(type);
                    Require(Frame().Any(Cyan) && (int)Get(world,"item")==type,"current instrument is painted "+type);
                    if(type==508 || type==494)Image(type.ToString());
                }
                Require(texture.IsDisposed,"retired instrument releases its own texture");
                // Supply a confirmed frame to the display only. PitchChecks
                // exercises the actual native sound consumers separately.
                var read=guide.GetType().Assembly.GetType("JueMingR.TerrariaHost.Instruments.InstrumentFrame",true)
                    .GetMethod("TryRead",BindingFlags.Static|BindingFlags.NonPublic);
                object[] args={p,null};Require((bool)read.Invoke(null,args),"capture a native frame");
                Call(Get(guide,"Strikes"),"Record",args[1]);Main.mouseX=720;Main.mouseY=364;
                var split=Frame();
                Require(split.Any(Cyan) && split.Any(c=>c.R>245 && c.G>210 && c.B<120),"mouse and confirmed strike keep distinct highlights");
                Image("split");
                Call(Get(guide,"Strikes"),"Clear");
                Together(context,graphics,output,Draw);
                texture=(Texture2D)Get(world,"sector");p.inventory[p.selectedItem]=new Item();
                Require(!Frame().Any(c=>c.A!=0) && texture.IsDisposed,"empty hand draws nothing and retires resources");
                p.HeldItem.SetDefaults(508);Frame();texture=(Texture2D)Get(world,"sector");
                int draws=(int)Get(world,"Draws");builds=(int)Get(world,"AtlasBuilds");
                Require((bool)Call(guide,"SetEnabled",false) && texture.IsDisposed,"turning off immediately disposes the sector");
                Require(!Frame().Any(c=>c.A!=0) && draws==(int)Get(world,"Draws") && builds==(int)Get(world,"AtlasBuilds"),
                    "off performs no preparation or drawing");
                Console.WriteLine("PASS instrument guide: eight held items, drum warning, separate strike, zoom, shared batch, empty hand and disposal.");
            }
            finally
            {
                Call(guide,"SetEnabled",previous);Call(world,"Clear");
                p.inventory[p.selectedItem]=oldItem;p.position=position;p.gravDir=gravity;Main.tile[40,40]=tile;
                Main.GameViewMatrix=view;Main.screenPosition=camera;Main.screenWidth=w;Main.screenHeight=h;Main.mouseX=x;Main.mouseY=y;
            }
        }

        private static void Together(object context,ProbeGraphics graphics,string output,Action guide)
        {
            var host=Get(context,"CombatObservation");var layer=Get(host,"Explosions");
            var status=Get(host,"LayerStatus");var old=(ObservationOptions)Get(host,"Options");
            var grapple=Get(Get(context,"Movement"),"rangeLayer");
            var player=Main.LocalPlayer;var hook=player.miscEquips[4];var hooks=Main.projHook;
            var prior=Main.tile[25,35];
            try
            {
                Set(host,"LayerStatus",Enum.Parse(status.GetType(),"Ready"));
                NativeCombatObservationChecks.Save(host,new ObservationOptions().Toggle(ObservationOptions.ExplosionRangeField));
                var tile=new Tile{type=TileID.Explosives};tile.active(true);Main.tile[25,35]=tile;
                Main.projHook=(bool[])hooks.Clone();Main.projHook[13]=true;player.miscEquips[4]=new Item();player.miscEquips[4].SetDefaults(ItemID.GrapplingHook);
                var style=new GrappleRangeOptions(enabled:true).WithOpacity(100).WithRgb(0xFF00FF);
                NativeQuickItemChecks.BeginWorldStep();Call(layer,"Prepare");
                void Scene(){Call(grapple,"Draw",style);Call(layer,"Draw");guide();}
                var pixels=graphics.Pixels(Scene,Main.GameViewMatrix.ZoomMatrix);
                Require(pixels.Any(c=>c.R>160 && c.B>160 && c.G<90) && pixels.Any(c=>c.R>150 && c.B<125 && c.G<125) &&
                    pixels.Any(c=>c.B>230 && c.G>225 && c.R<180),"hook, placed explosive and instrument share the same native batch");
                graphics.Image(Path.Combine(output,"instrument-ranges.png"),Scene,Main.GameViewMatrix.ZoomMatrix);
            }
            finally
            {
                player.miscEquips[4]=hook;Main.projHook=hooks;Main.tile[25,35]=prior;
                Set(host,"LayerStatus",status);Call(layer,"Recover");NativeCombatObservationChecks.Save(host,old);
            }
        }
    }
}
