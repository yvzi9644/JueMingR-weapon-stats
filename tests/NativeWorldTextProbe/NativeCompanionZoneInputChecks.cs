using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Called inside the Follow CPU fixture's isolated world, with synthetic
    // textures and SpriteBatch/ItemsRenderer.Pass sinks. The toolbar still
    // measures and checks its actual layout and resource generation.
    internal static class NativeCompanionZoneInputChecks
    {
        private static bool fail;
        private static bool Atlas()
        {
            if (fail) { fail=false; throw new InvalidOperationException("controlled zone atlas upload"); }
            return true;
        }
        private static bool NoGpu() => false;

        internal static void Run(object context)
        {
            var shell=Get(context,"Shell"); var input=Get(context,"Input");
            var layer=Get(Get(context,"Blueprint"),"World");
            var zones=shell.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones",true);
            var bar=Get(shell,"zoneToolbar"); var overlay=Get(shell,"zoneOverlay");
            var worker=context.GetType().DeclaringType;
            var field=AccessTools.Field(worker,"postfixContext"); var old=field.GetValue(null);
            var status=AccessTools.Field(worker,"entityLayerStatus"); var oldStatus=status.GetValue(null);
            var camera=Main.screenPosition;
            var patch=new Harmony("JueMingR.Tests.ZoneCadence");
            object Read(string key) => AccessTools.Property(zones,key).GetValue(null);
            void Pump() => AccessTools.Method(zones,"Pump").Invoke(null,new object[]{Terraria.Program.SavePath});
            int At(object map,int x,int y)=>Convert.ToInt32(Call(map,"At",x,y));
            Vector2 Tile(int x,int y)=>new Vector2(x*16+8,y*16+8);
            Vector2 Button(int i)=>NativeToolsUiChecks.Point(Get(((Array)Get(bar,"buttons")).GetValue(i),"Rect"));
            void Sample(Vector2 point,bool down,bool draw,bool escape=false)
            {
                if(draw)
                {
                    Call(Get(layer,"geometry"),"BeginTick");
                    Call(context,"DrawWorldLayers"); Call(shell,"DrawLayer");
                }
                Call(input,"BeginUpdate"); Call(shell,"BeforeInput");
                NativeToolsUiChecks.Mouse(point,down);
                var mouse=new List<string>(); if(down)mouse.Add("Mouse1");
                Call(input,"AfterNativeMouse",mouse);
                Require(mouse.Count==0,"the real zone editor owns each mouse press");
                PlayerInput.Triggers.Reset(); PlayerInput.Triggers.Current.MouseLeft=mouse.Contains("Mouse1");
                PlayerInput.Triggers.Update(); Main.mouseLeft=down;
                Call(input,"AfterMapping"); Main.keyState=escape?new KeyboardState(Keys.Escape):new KeyboardState();
                Call(input,"AfterKeyboardRefresh"); Call(shell,"ProcessInput");
                PlayerInput.Triggers.Current.CopyInto(Main.LocalPlayer);
                Require(!Main.LocalPlayer.controlUseItem && !Main.mouseLeft && !(bool)Get(shell,"Failed"),
                    "no native item use or failed shell");
                Call(context,"UpdateRuntime"); Call(context,"UpdateShell"); Pump();
            }
            void Click(int button)
            {
                var point=Button(button);
                Sample(point,false,true); Sample(point,true,false); Sample(point,false,true);
            }
            void Open()
            {
                NativeQuickItemChecks.Until(()=>{Pump();return (bool)Read("CanEdit");});
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                Require((bool)Call(shell,"StartZoneEditor"),"open real zone draft");
                Sample(Tile(12,12),false,true);
                Require((bool)Get(bar,"Current"),"actual bottom toolbar submitted");
            }
            try
            {
                field.SetValue(null,context);
                var layers=new List<GameInterfaceLayer>{new LegacyGameInterfaceLayer("Vanilla: Ingame Options",()=>true,InterfaceScaleType.UI)};
                AccessTools.Method(worker,"EnsureEntityLayer").Invoke(null,new object[]{layers,true});
                Main.screenPosition=Vector2.Zero;
                patch.Patch(AccessTools.Method(Get(bar,"renderer").GetType(),"Pass"),new HarmonyMethod(typeof(NativeCompanionZoneInputChecks),nameof(NoGpu)));
                patch.Patch(AccessTools.Method(overlay.GetType(),"EnsureAtlas"),new HarmonyMethod(typeof(NativeCompanionZoneInputChecks),nameof(Atlas)));
                Set(overlay,"atlas",NativeTargetMotionInputChecks.CpuTexture(304,288).Value);
                var renderer=Get(shell,"renderer");
                Require((bool)Call(renderer,"RefreshResources"),"CPU page resources before zone entry");
                Call(renderer,"Prepare",Get(shell,"State"),960f,640f,1f);
                Open(); Click(0);
                var draft=Get(Get(shell,"zoneEditor"),"Draft");
                var a=Tile(12,12); var b=Tile(18,17);
                Sample(a,false,true); Sample(a,true,false);
                Main.screenPosition=Vector2.UnitX;
                Sample(b,true,false,true); Main.screenPosition=Vector2.Zero;
                Require((bool)Get(shell,"EditingZones"),"Escape with stale coordinates cancels only the drag");
                Sample(b,false,true);
                Sample(a,true,false); fail=true; Sample(b,true,true);
                Require(!fail && GetOptional(shell,"shownEditor")==null,
                    "an upload failure retires the old world");
                Sample(b,true,true); Sample(b,false,false);
                Require(!(bool)Get(draft,"CanUndo"),"a recovered drawing never replays held input");
                Sample(a,true,true); Sample(b,false,false);
                Require(At(Get(draft,"Map"),12,12)==1 && At(Get(draft,"Map"),18,17)==1 && At(Get(draft,"Map"),19,17)==0,
                    "press on a draw and release without redraw paints just the closed rectangle");
                Sample(Tile(20,18),false,true); Sample(Tile(20,18),true,false); Sample(Tile(23,20),false,true);
                Require(At(Get(draft,"Map"),23,20)==1 && At(Read("Current"),12,12)==0,
                    "press between draws and release on the next draw changes the draft alone");
                long before=(long)Read("AcceptedCommand");
                Click(8);
                NativeQuickItemChecks.Until(()=>{Pump(); Call(context,"UpdateShell"); return !(bool)Get(shell,"EditingZones");});
                Require((long)Read("CompletedCommand")==before+1 && At(Read("Current"),18,17)==1 && At(Read("Current"),23,20)==1,
                    "one confirmed edit survives the actual worker receipt");
                Open(); Click(9);
                Require(!(bool)Get(shell,"EditingZones") && (long)Read("AcceptedCommand")==before+1,"reopen and cancel without saving");
                Console.WriteLine("PASS zones CPU real owner, both 2:1 phases, camera change, atlas exception, fresh drag and worker acknowledgement");
            }
            finally
            {
                Set(overlay,"atlas",null); Call(shell,"RetireZones");
                patch.UnpatchAll(patch.Id); Main.screenPosition=camera;
                field.SetValue(null,old); status.SetValue(null,oldStatus);
            }
        }
    }
}
