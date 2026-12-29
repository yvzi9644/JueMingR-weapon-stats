using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.Graphics.Light;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeSpelunkerChecks
    {
        internal static void Run(object context,ProbeGraphics graphics)
        {
            var shell=Get(context,"Shell");var state=Get(shell,"State");var renderer=Get(shell,"renderer");
            var controls=Get(renderer,"MapControls");var owner=Get(controls,"host");
            NativeQuickItemChecks.Until(()=>(bool)Get(owner,"SpelunkerAvailable"));
            Require(!(bool)Get(owner,"SpelunkerEnabled"),"new map preference starts disabled");
            Call(state,"Navigate",2);Call(state,"RestoreVisible");Call(renderer,"RefreshResources");
            Call(renderer,"Prepare",state,960f,760f,1f);
            var layout=Get(state,"Layout");var elements=((IEnumerable)Get(layout,"Elements")).Cast<object>().ToArray();
            var label=elements.Single(e=>(string)GetOptional(e,"Text")=="洞穴探险原色高亮");
            var key=elements.Single(e=>(string)GetOptional(e,"HotkeyTarget")=="spelunker.toggle");
            Hint(state,shell,renderer,layout,Get(label,"HintRect"),"使洞穴探险效果不辣眼睛");
            Hint(state,shell,renderer,layout,Get(key,"Rect"),"双击设置功能开关快捷键");
            Action<bool> enable=value=>
            {
                var command=elements.Single(e=>Get(e,"Command").ToString()==(value?"SpelunkerEnable":"SpelunkerDisable"));
                Call(controls,"Execute",Get(command,"Command"));
                Require((bool)Get(owner,"SpelunkerEnabled")==value,"map switch controls the actual lighting owner");
            };
            Call(state,"Close");
            // NativeQuickItemChecks has no world lighting pass. Set the
            // vanilla ore/solid facts for a dark isolated 16x16 XNB sample.
            const ushort ore=7;
            var perspective=new Player();
            var drawing=new TileDrawing(null);Set(drawing,"_perspectivePlayer",perspective);
            var old=Main.tile[60,60];var oldBatch=Main.tileBatch;var oldMode=Lighting.Mode;
            var glow=Main.tileGlowMask[ore];bool solid=Main.tileSolid[ore],treasure=Main.tileSpelunker[ore];
            Main.tileGlowMask[ore]=-1;Main.tileSolid[ore]=Main.tileSpelunker[ore]=true;
            var tile=Main.tile[60,60]=new Tile{type=ore,frameX=18,frameY=18};tile.active(true);
            graphics.LoadTexture("Tile","Images/Tiles_7",ore);
            Main.tileBatch=new TileBatch(graphics.GraphicsDevice);
            try
            {
                foreach(var mode in new[]{LightMode.Color,LightMode.White,LightMode.Retro,LightMode.Trippy})
                {
                    Lighting.Mode=mode;
                    foreach(int count in Lighting.NotRetro?new[]{4,9}:new[]{1})
                    {
                        Set(drawing,"_highQualityLightingRequirement",count==9?Color.Black:Color.White);
                        Set(drawing,"_mediumQualityLightingRequirement",Color.Black);
                        Func<bool,bool,bool,Color[]> pixels=(effect,active,paint)=>
                        {
                            perspective.findTreasure=effect;enable(active);tile.fullbrightBlock(paint);
                            var result=graphics.Pixels(()=>
                            {
                                Main.tileBatch.Begin();
                                Call(drawing,"DrawSingleTile",new Vector2(960,960),Vector2.Zero,60,60);
                                // The layered queue reserves powers of two. Count the
                                // submitted sprites, not reserved storage capacity.
                                int sprites=(bool)Get(Main.tileBatch,"_layeredSortingEnabled")
                                    ? (int)Get(((Array)Get(Main.tileBatch,"_batches")).GetValue((int)Get(Main.tileBatch,"_currentBatchIndex")),"Length")
                                    : (int)Get(Main.tileBatch,"_queuedSpriteCount");
                                Main.tileBatch.End();
                                Require(sprites==count,"expected "+count+" actual native tile pieces, got "+sprites+" mode "+mode);
                            },Matrix.Identity,16,16);
                            Require(tile.fullbrightBlock()==paint,"lighting must not alter the tile");
                            return result;
                        };
                        var yellow=pixels(true,false,false);var lit=pixels(true,true,false);var reference=pixels(false,false,true);
                        Require(lit.Any(p=>p.A>0) && lit.SequenceEqual(reference) && !lit.SequenceEqual(yellow),"native final pixels must match coating and differ from vanilla treasure, "+mode+" slices="+count);
                    }
                }
                foreach(var sample in new[]{new[]{185,576,18,1},new[]{185,558,18,0},new[]{186,1170,0,1},new[]{186,1188,0,0},new[]{1,0,0,0},new[]{7,0,0,1}})
                {
                    tile.fullbrightBlock(false);enable(true);
                    foreach(bool effect in new[]{true,false})
                    {
                        perspective.findTreasure=effect;
                        var args=new object[]{60,60,tile,(ushort)sample[0],(short)sample[1],(short)sample[2],Color.Black,false};
                        Call(drawing,"DrawAnimatedTile_AdjustForVisionChangers",args);
                        var light=(Color)Call(drawing,"DrawTiles_GetLightOverride",60,60,tile,args[3],args[4],args[5],args[6]);
                        Require(light==(effect && sample[3]==1?Color.White:Color.Black),"animated path respects perspective, type and adjusted frame");
                    }
                }
                Console.WriteLine("PASS Spelunker native Color, White, Retro, Trippy dark ore pixels, 4/9-slice coating equivalence, animated vision frames, unmodified tile and exact map hints.");
            }
            finally
            {
                Main.tileBatch.Dispose();Main.tileBatch=oldBatch;Lighting.Mode=oldMode;Main.tile[60,60]=old;
                Main.tileGlowMask[ore]=glow;Main.tileSolid[ore]=solid;Main.tileSpelunker[ore]=treasure;
                enable(false);
            }
        }
        private static void Hint(object state,object shell,object renderer,object layout,object rect,string expected)
        {
            Call(state,"ScrollTo",Math.Max(0,(float)Get(rect,"Y")-20));
            var view=Call(Get(layout,"Viewport"),"Offset",Get(state,"X"),Get(state,"Y"));
            float x=(float)Get(view,"X")+(float)Get(rect,"X")+4,y=(float)Get(view,"Y")+(float)Get(rect,"Y")-(float)Get(state,"Scroll")+4;
            var input=Activator.CreateInstance(state.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.F5Input"));
            Set(input,"Width",960f);Set(input,"Height",760f);Set(input,"Scale",1f);Set(input,"X",x);Set(input,"Y",y);Set(input,"Active",true);Set(input,"Focused",true);
            Call(state,"Update",input);
            var bounds=Activator.CreateInstance(rect.GetType(),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{8f,8f,944f,744f},null);
            Call(renderer,"PrepareHints",state,Get(shell,"items"),false,false,bounds,view,Get(renderer,"font"),Get(renderer,"hintMeasure"));
            var hint=Get(renderer,"HintLayout");
            Require((bool)Get(hint,"Visible") && string.Concat(((IEnumerable)Get(hint,"Lines")).Cast<object>().Select(line=>(string)Get(line,"Text")))==expected,"actual final map hint: "+expected);
        }
    }
}
