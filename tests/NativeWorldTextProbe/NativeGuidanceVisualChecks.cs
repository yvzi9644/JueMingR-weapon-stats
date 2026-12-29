using System;
using System.IO;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Guidance;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeGuidanceVisualChecks
    {
        private const BindingFlags Flags = NativeGuidanceChecks.Flags;
        internal static void Run(ProbeGraphics graphics, string output)
        {
            Directory.CreateDirectory(output); string root=Path.Combine(Terraria.Program.SavePath,"guidance-visual"); Directory.CreateDirectory(root);
            Main.gameMenu=Main.dedServ=Main.hideUI=Main.mapFullscreen=Main.inFancyUI=Main.onlyDrawFancyUI=Main.ingameOptionsWindow=false;
            Main.netMode=Main.myPlayer=0; Main.screenWidth=960;Main.screenHeight=640; Main.screenPosition=Vector2.Zero;
            typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,Matrix.Identity);
            typeof(Terraria.GameInput.PlayerInput).GetField("_originalScreenWidth",Flags).SetValue(null,960);
            typeof(Terraria.GameInput.PlayerInput).GetField("_originalScreenHeight",Flags).SetValue(null,640);
            Main.GameViewMatrix=new Terraria.Graphics.SpriteViewMatrix(graphics.GraphicsDevice); Main.GameViewMatrix.SetViewportOverride(new Viewport(0,0,960,640));
            Main.player[0]=new Player {active=true,accCritterGuide=true,position=new Vector2(470,320),gravDir=1}; Main.ActiveWorldFileData=new Terraria.IO.WorldFileData(Path.Combine(root,"isolated.wld"),false);
            Main.ActivePlayerFileData=new Terraria.IO.PlayerFileData(Path.Combine(root,"isolated.plr"),false){Player=Main.LocalPlayer};
            Main.npc=new NPC[Main.maxNPCs]; Main.npc[1]=NativeGuidanceChecks.Npc(1,45,4,1300); Main.npc[1].GivenName="稀有目标长名字：金色生物与待救角色";
            Main.npc[2]=NativeGuidanceChecks.Npc(2,368,0,2500); Main.npc[3]=NativeGuidanceChecks.Npc(3,4,0,150); Main.npc[3].boss=true;
            Main.player[0].armor[3]=NativeGuidanceEquipmentChecks.Accessory(Terraria.ID.ItemID.Toolbelt);
            Main.maxTilesX=8400;Main.maxTilesY=2400;Main.worldSurface=400;Main.dayTime=true; Main.eclipse=false;Main.invasionType=0;
            Main.dedServ=true;try{System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Terraria.Graphics.Capture.CaptureManager).TypeHandle);}finally{Main.dedServ=false;}
            var assembly=Assembly.LoadFrom(Path.Combine(Program.Repository,"artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll"));
            NativeGuidanceVisualRepairChecks.Stroke(graphics,assembly);
            object context=Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Phase0SHarmonyWorker").GetNestedType("PostfixContext",Flags),Flags,null,
                new object[]{"direction-equipment-"+new string('8',40),Path.Combine(root,"evidence.txt"),root},null);
            try
            {
                Call(context,"InitializeRuntime",true); object host=Get(context,"Guidance"),world=Get(host,"World"),input=Get(context,"Input");
                foreach(string flag in new[]{"mapped","finalized","nativePermission"})Set(input,flag,true);Set(input,"IsFocused",true);Set(input,"quarantine",false);
                NativeGuidanceChecks.Until(()=>{Call(context,"UpdateRuntime");return(bool)Get(host,"ControlsEnabled");});
                Set(host,"LayerStatus",Enum.Parse(assembly.GetType("JueMingR.TerrariaHost.Rendering.WorldLayerStatus"),"Ready"));
                foreach(GuidanceKind kind in Enum.GetValues(typeof(GuidanceKind)))Call(host,"SetEnabled",kind,true);
                Action<string> scene=name=>
                {
                    Call(context,"UpdateRuntime");Call(world,"Prepare");
                    graphics.Image(Path.Combine(output,name+".png"),()=>
                    {
                        Vector2 center=Main.LocalPlayer.Center-Main.screenPosition; if(Main.LocalPlayer.gravDir==-1)center.Y=Main.screenHeight-center.Y;
                        var pixel=TextureAssets.MagicPixel.Value;
                        Main.spriteBatch.Draw(pixel,new Rectangle((int)center.X-8,(int)center.Y-15,16,30),new Rectangle(0,0,1,1),new Color(90,140,185));
                        Call(world,"Draw");
                    },Main.GameViewMatrix.ZoomMatrix);
                    Require((int)Get(world,"Failures")==0,"actual Guidance GPU draw stays healthy: "+name);
                };
                Call(host,"SetEnabled",GuidanceKind.Merchant,false);Call(host,"SetEnabled",GuidanceKind.Equipment,false);
                for(int i=0;i<4;i++)
                {
                    double angle=new[]{0,22.7,91.3,179.4}[i]*Math.PI/180;
                    Main.npc[1].position=Main.LocalPlayer.Center+new Vector2((float)Math.Cos(angle),(float)Math.Sin(angle))*900-new Vector2(10,20);
                    scene("rare-continuous-"+i);
                }
                Main.GameViewMatrix.Zoom=new Vector2(1.5f);Main.LocalPlayer.gravDir=-1;Main.screenPosition=new Vector2(170,20);scene("rare-inverted-zoom-camera");
                Main.GameViewMatrix.Zoom=Vector2.One;Main.LocalPlayer.gravDir=1;Main.screenPosition=Vector2.Zero;
                Main.npc[1].position=Main.LocalPlayer.Center+new Vector2(8,0)-new Vector2(10,20);scene("rare-close-target");
                var oldTiles=Main.tile;var oldPosition=Main.LocalPlayer.position;
                var metricsField=typeof(Main).GetField("_playerSceneMetrics",Flags);var oldMetrics=metricsField.GetValue(null);
                var oldLanguage=Terraria.Localization.Language.ActiveCulture.Name;
                try
                {
                    Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");Lang.InitializeLegacyLocalization();Terraria.Map.MapHelper.Initialize();
                    var metrics=new SceneMetrics{BestOreType=7};Set(metrics,"LastScanTime",Main.GameUpdateCount);
                    Set(metrics,"BestOrePosition",new Point(30,21));metricsField.SetValue(null,metrics);
                    Main.tile=new Tile[64,64];Main.tile[30,21]=new Tile{type=7};Main.tile[30,21].active(true);
                    Main.LocalPlayer.accOreFinder=true;
                    Vector2 target=new Vector2(488,344);
                    Color[] Draw()=>graphics.Pixels(()=>Call(world,"Draw"),Main.GameViewMatrix.ZoomMatrix);
                    bool Red(Color c)=>c.R>180 && c.G<50 && c.B<50;
                    bool Gold(Color c)=>c.R>180 && c.G>150 && c.B<130;
                    foreach(float distance in new[]{79.99f,80f,80.01f})
                    {
                        Main.LocalPlayer.Center=target-new Vector2(distance,0);
                        Main.npc[1].Center=target;
                        scene(distance<80?"treasure-under-five":distance==80?"treasure-five":"treasure-past-five");
                        var pixels=Draw();
                        Require((bool)Get(world,"treasureTextVisible") && pixels.Any(Red) &&
                            (string)Get(Get(world,"TreasureText"),"content")==Terraria.Localization.Language.GetTextValue("MapObject.Copper")+"\n约5格",
                            "the localized copper name and rounded distance stay in view on both sides of 80px");
                        Require((bool)Get(world,"rareVisible")== (distance>=80) && (bool)Get(world,"treasureVisible")== (distance>=80) &&
                            pixels.Any(Gold)==(distance>=80) && !(bool)Get(world,"rareOutside"),"only the two arrows switch at five unrounded tiles");
                    }
                    var texture=Get(world,"arrow");
                    Main.npc[1].GivenName="松露虫";
                    foreach(float gravity in new[]{1f,-1f})
                    {
                        Main.LocalPlayer.gravDir=gravity;
                        Main.GameViewMatrix.Zoom=new Vector2(gravity>0?1:1.4f);
                        Main.LocalPlayer.Center=target-new Vector2(0,160*gravity);
                        Main.npc[1].Center=Main.LocalPlayer.Center+new Vector2(0,900*gravity);
                        Main.screenPosition=gravity>0 ? Vector2.Zero : new Vector2(335,318);
                        typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,Matrix.CreateScale(gravity>0?1f:1.25f));
                        scene(gravity>0?"treasure-down-rare":"treasure-edge-zoom-inverted");
                        VerifyLabels(world,Draw(),Red,Gold);
                    }
                    Main.LocalPlayer.gravDir=1;Main.GameViewMatrix.Zoom=Vector2.One;Main.screenPosition=Vector2.Zero;
                    typeof(Main).GetField("_uiScaleMatrix",Flags).SetValue(null,Matrix.Identity);
                    Main.LocalPlayer.Center=target-new Vector2(48,64);
                    Main.npc[1].Center=target;scene("treasure-diagonal-five");
                    Require((bool)Get(world,"rareVisible") && (bool)Get(world,"treasureVisible") &&
                        Vector2.Distance((Vector2)Get(world,"rarePoint"),(Vector2)Get(world,"treasurePoint"))>=32 &&
                        ReferenceEquals(texture,Get(world,"arrow")),"disjoint sprites reuse the same live resource");
                    ((Texture2D)texture).Dispose();scene("treasure-recovered-resource");
                    Require(!ReferenceEquals(texture,Get(world,"arrow")),"a disposed shared arrow is recreated");
                    Main.LocalPlayer.Center=target-Vector2.UnitX*48;
                    Main.screenPosition=target-new Vector2(-20,320);
                    scene("treasure-close-rare-offscreen");
                    Require(!(bool)Get(world,"rareVisible") && (bool)Get(world,"rareOutside") && Draw().Any(Gold),
                        "offscreen rare label does not depend on its arrow being enabled");
                    Main.screenPosition=Vector2.Zero;Main.tile[30,21].active(false);scene("treasure-mined");
                    Require(!Draw().Any(c=>c.A>0),"mined treasure and nearby on-screen rare leave no label or arrow");
                }
                finally
                {
                    Main.tile=oldTiles;metricsField.SetValue(null,oldMetrics);Main.LocalPlayer.position=oldPosition;
                    Main.LocalPlayer.accOreFinder=false;
                    Terraria.Localization.LanguageManager.Instance.SetLanguage(oldLanguage);Lang.InitializeLegacyLocalization();Terraria.Map.MapHelper.Initialize();
                }
                Main.screenWidth=640;Main.screenHeight=360;Main.GameViewMatrix.SetViewportOverride(new Viewport(0,0,640,360));
                Main.LocalPlayer.position=new Vector2(5000,4950);Main.screenPosition=new Vector2(4930,4650);
                Main.npc[1].GivenName=new string('稀',100)+"长名字";Main.npc[1].position=Main.LocalPlayer.Center-new Vector2(900,200);
                scene("rare-small-viewport-long-name");
                Main.screenWidth=960;Main.screenHeight=640;Main.GameViewMatrix.SetViewportOverride(new Viewport(0,0,960,640));Main.LocalPlayer.position=new Vector2(470,320);Main.screenPosition=Vector2.Zero;
                Call(host,"SetEnabled",GuidanceKind.Rare,false);Call(host,"SetEnabled",GuidanceKind.Merchant,true);scene("merchant-offscreen-location");
                Call(host,"SetEnabled",GuidanceKind.Equipment,true);
                PopupText.popupText=new PopupText[20];for(int i=0;i<20;i++)PopupText.popupText[i]=new PopupText(); Main.showItemText=true;
                Main.combatText=new CombatText[100];for(int i=0;i<100;i++)Main.combatText[i]=new CombatText();
                object feedback=Activator.CreateInstance(assembly.GetType("JueMingR.TerrariaHost.Items.ItemDiscardFeedback"),Flags,null,new object[]{(Func<bool>)(()=>true)},null);
                Call(feedback,"Complete",Main.LocalPlayer,"石块",3);
                var item=new Item();item.SetDefaults(Terraria.ID.ItemID.CopperShortsword);
                PopupText.NewText(PopupTextContext.ItemReforge,item,Main.LocalPlayer.Center-new Vector2(0,32),1,true);
                Main.combatText[0]=new CombatText{active=true,text="123",position=Main.LocalPlayer.Top-new Vector2(15,45),scale=1,alpha=1,lifeTime=45,color=Color.OrangeRed};
                for(int i=0;i<20;i++)if(PopupText.popupText[i].active)PopupText.popupText[i].scale=1;
                Call(context,"UpdateRuntime");Call(world,"Prepare");
                graphics.Image(Path.Combine(output,"equipment-native-coexistence.png"),()=>
                {
                    PopupText.DrawItemTextPopups(1); var t=Main.combatText[0]; var font=FontAssets.CombatText[0].Value;
                    var half=font.MeasureString(t.text)*.5f;
                    // Same native CombatText draw arguments from .8 Main's
                    // inline loop; no AI, damage or game update is executed.
                    Main.spriteBatch.DrawString(font,t.text,t.position-Main.screenPosition+half,t.color,t.rotation,half,t.scale,SpriteEffects.None,0);
                    Call(world,"Draw");
                },Main.GameViewMatrix.ZoomMatrix);
                Require((int)Get(world,"Failures")==0,"native popup/combat + equipment actual font draw");
                object shell=Get(context,"Shell"),state=Get(shell,"State"),renderer=Get(shell,"renderer");Call(renderer,"RefreshResources");Set(state,"Ready",true);
                foreach(int page in new[]{1,2,8})
                {
                    Call(state,"Navigate",page);Call(state,"RestoreVisible");Call(renderer,"Prepare",state,960f,640f,1f);
                    graphics.Image(Path.Combine(output,"guidance-f5-page-"+page+".png"),()=>Call(renderer,"Draw",state,Matrix.Identity,false,false),Matrix.Identity);
                }
                NativeGuidanceVisualRepairChecks.Cadence(graphics,context,host);
                NativeGuidanceVisualRepairChecks.LargeWindow(graphics,context,host,output);
                Console.WriteLine("PASS: actual-resource Guidance previews produced; inspect images for appearance (not live game acceptance).");
            }
            finally{StopContext(context);}
        }
        private static void VerifyLabels(object world, Color[] pixels, Func<Color,bool> red, Func<Color,bool> gold)
        {
            var zoom=Main.GameViewMatrix.ZoomMatrix;
            Rectangle Arrow(string field)
            {
                var p=Vector2.Transform((Vector2)Get(world,field),zoom);
                return new Rectangle((int)p.X-15,(int)p.Y-15,30,30);
            }
            Rectangle Label(string field,string text)
            {
                var p=(Vector2)Get(world,field);var layout=Get(world,text);
                return new Rectangle((int)p.X,(int)p.Y,(int)Math.Ceiling((float)Get(layout,"Width")),(int)Math.Ceiling((float)Get(layout,"Height")));
            }
            bool Contains(Rectangle area,Func<Color,bool> match)
            {
                for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++)
                    if(match(pixels[y*Main.screenWidth+x]))return true;
                return false;
            }
            var center=Main.LocalPlayer.Center-Main.screenPosition;
            if(Main.LocalPlayer.gravDir==-1)center.Y=Main.screenHeight-center.Y;
            center=Vector2.Transform(center,zoom);
            var player=new Rectangle((int)center.X-10,(int)center.Y-21,20,42);
            var rare=Label("rareLabel","RareText");var treasure=Label("treasureLabel","TreasureText");
            var a=Arrow("rarePoint");var b=Arrow("treasurePoint");
            var viewport=new Rectangle(0,0,Main.screenWidth,Main.screenHeight);
            Require((bool)Get(world,"rareOutside") && (bool)Get(world,"treasureTextVisible") &&
                viewport.Contains(a) && viewport.Contains(b) && viewport.Contains(rare) && viewport.Contains(treasure) &&
                !rare.Intersects(treasure) && !a.Intersects(b) &&
                new[]{a,b,player}.All(area=>!area.Intersects(rare) && !area.Intersects(treasure)) &&
                Contains(rare,gold) && Contains(treasure,red) && Contains(a,gold) && Contains(b,red),
                "same downward bearing has two distinct labels and two arrows with real pixels, including at the inverted zoomed edge");
        }
    }
}
