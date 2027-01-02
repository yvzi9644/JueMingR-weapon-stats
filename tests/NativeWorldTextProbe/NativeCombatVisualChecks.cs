using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Platform.Hotkeys;
using JueMingR.Platform.Combat;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeToolsUiChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatVisualChecks
    {
        private static int worldTextCalls,weaponSolveCalls;
        private static void CountWorldText(){worldTextCalls++;}
        private static void CountWeaponSolve(){weaponSolveCalls++;}
        internal static void RunHud(object context,ProbeGraphics graphics,string output)
        {
            Directory.CreateDirectory(output);NativeCombatAimChecks.Initialize();World(context,graphics,output);
            NativeCombatEventRetirementChecks.Run(context,graphics);
            Console.WriteLine("PASS HUD closeout: no corner text, real path/collision pixels, truncated/empty paths, repeated Draw without prediction/weapon solving, OFF and actual event receipts.");
        }
        internal static void Run(object context,ProbeGraphics graphics,string output)
        {
            Directory.CreateDirectory(output);Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");
            var shell=Get(context,"Shell");var state=Get(shell,"State");var combat=Get(context,"Combat");var renderer=Get(shell,"renderer");var drag=Get(shell,"CombatInterval");
            var settings=(CombatSettings)Get(combat,"Settings");NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return settings.Ready;});
            NativeCombatUiChecks.Run(context);Call(shell,"CloseAndSubmitPosition");
            foreach(var size in new[]{new[]{960,760,100},new[]{960,440,100},new[]{1440,900,150},new[]{960,640,50}})
            {
                Main.screenWidth=size[0];Main.screenHeight=size[1];PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=size[2]/100f;
                UiFrame(context,Vector2.Zero,false);UiFrame(context,Vector2.Zero,false,Keys.F5);UiFrame(context,Vector2.Zero,false);Nav(context,8);
                var layout=Get(state,"Layout");var elements=((IEnumerable)Get(layout,"Elements")).Cast<object>().ToArray();
                string[] names={"自动连点","链球连击","自动切鞭","光剑快切","完美左轮","省力魔法绳","自动转向","装备提示","自动汇报","哥布林必死"};
                var labels=names.Select(n=>elements.Single(e=>(string)GetOptional(e,"Text")==n)).ToArray();
                Require(labels.Zip(labels.Skip(1),(a,b)=>(float)Get(Get(a,"Rect"),"Y")<(float)Get(Get(b,"Rect"),"Y")).All(x=>x),"combat rows keep the owner-requested order with auto whip directly under flail");
                var field=elements.Single(e=>Get(e,"Command").ToString()=="CombatInterval");
                Require((float)Get(Get(field,"Rect"),"Width")-66==108,"owner-requested track doubles from 54 to 108 logical pixels");
                Require(Math.Abs(CenterY(field)-CenterY(labels[3]))<.01f,"interval remains vertically centered in quick-switch row");
                Image("page");
                int priorGeneration=(int)Get(layout,"Generation");float priorRowY=(float)Get(Get(labels[0],"Rect"),"Y");
                Observation(context,graphics,output,size);
                // Observation performs real OFF/ON/condition commits and thus
                // replaces layout elements. Coordinates must come from the
                // current generation, exactly as the UI release gate requires.
                layout=Get(state,"Layout");elements=((IEnumerable)Get(layout,"Elements")).Cast<object>().ToArray();labels=names.Select(n=>elements.Single(e=>(string)GetOptional(e,"Text")==n)).ToArray();field=elements.Single(e=>Get(e,"Command").ToString()=="CombatInterval");
                Console.WriteLine("VISUAL layout before="+priorGeneration+" current="+Get(layout,"Generation")+" autoClickY old="+priorRowY+" current="+Get(Get(labels[0],"Rect"),"Y"));
                if(size[1]==760)
                {
                    string[] descriptions={"补全原版不支持连点的物品","长按右键触发连击","按实际buff栏位自动切快捷栏的鞭子","按住右键快切快捷栏的光剑","按住左键最大程度发挥左轮威力","装备魔法绳后长按左键实现连点效果","固定方向的武器可以随时转头了","还得是穿渔夫套打boss","boss战结束后自动汇报","rnm 还钱！！"};
                    for(int i=0;i<labels.Length;i++)
                    {
                        UiFrame(context,Position(labels[i]),false);Image("description-"+i);
                        var hint=Get(renderer,"HintLayout");string shown=string.Concat(((IEnumerable)Get(hint,"Lines")).Cast<object>().Select(e=>(string)Get(e,"Text")));
                        Require((bool)Get(hint,"Visible") && shown==descriptions[i],"owner-approved actual hover text for "+names[i]+": "+shown);
                    }
                    foreach(var element in elements.Where(e=>Get(e,"Command").ToString().StartsWith("Combat") && Get(e,"Command").ToString().EndsWith("On")))
                    {
                        string command=Get(element,"Command").ToString();Click(context,Position(element));
                        NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});
                        Require(settings.CompletionSucceeded,"real F5 button commits "+command);
                    }
                    Require(settings.Value.EnabledMask==511,"all nine actual buttons update independent persisted settings");
                    NativeCombatCadenceChecks.Save(combat,new CombatOptions());
                    foreach(int value in new[]{0,12,30})
                    {
                        EnsureVisible(field);
                        UiFrame(context,Vector2.Zero,false);var track=Get(drag,"Track");Vector2 at=(new Vector2((float)Get(track,"X")+(float)Get(track,"Width")*value/30,(float)Get(track,"Y")+7))*Main.UIScale;
                        Vector2 pressAt=new Vector2((float)Get(track,"X")+(float)Get(track,"Width")/2,(float)Get(track,"Y")+7)*Main.UIScale;
                        long before=settings.AcceptedCommandId;UiFrame(context,pressAt,true);for(int i=0;i<8;i++)UiFrame(context,at,true);
                        Require((bool)Get(drag,"Captured") && settings.AcceptedCommandId==before,"drag preview never saves on held samples, value="+value+" capture="+Get(drag,"Captured")+" accepted="+settings.AcceptedCommandId+" before="+before);
                        UiFrame(context,at,false);NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});
                        Require(settings.Value.SwitchInterval==value && settings.AcceptedCommandId==before+1,"focused release saves exactly once at "+value);
                    }
                    UiFrame(context,Position(field),false);Image("interval-hint");Require((bool)Get(Get(renderer,"HintLayout"),"Visible"),"actual interval field has visible help");
                    var trackNow=Get(drag,"Track");Vector2 middle=new Vector2((float)Get(trackNow,"X")+(float)Get(trackNow,"Width")/2,(float)Get(trackNow,"Y")+7)*Main.UIScale;
                    long accepted=settings.AcceptedCommandId;UiFrame(context,middle,true);UiFrame(context,middle,true,Keys.Escape);UiFrame(context,Vector2.Zero,false,Keys.Escape);
                    Require(!(bool)Get(drag,"Captured") && settings.AcceptedCommandId==accepted && (bool)Get(Get(Get(context,"Input"),"Hotkeys"),"HasSuppressedKeys"),"Escape cancels draft and retains key tail beyond mouse release");
                    UiFrame(context,Vector2.Zero,false);UiFrame(context,middle,true);graphics.SetMouseFont(Terraria.GameContent.FontAssets.ItemStack.Value);UiFrame(context,middle,false);
                    Require(!(bool)Get(drag,"Captured") && settings.AcceptedCommandId==accepted,"font identity change cancels stale geometry before release");graphics.SetMouseFont(graphics.Font);UiFrame(context,Vector2.Zero,false);
                    var hotkey=elements.Single(e=>(string)GetOptional(e,"HotkeyTarget")=="combat.quick-switch");Vector2 keyPoint=Position(hotkey);Click(context,keyPoint);Click(context,keyPoint);
                    var popup=Get(shell,"HotkeyPopup");Require((bool)Get(popup,"Visible") && (string)Get(popup,"Target")=="combat.quick-switch","actual adjacent binding opens its own action");
                    PopupClick(context,popup,"Record");UiFrame(context,Vector2.Zero,false,Keys.LeftControl);UiFrame(context,Vector2.Zero,false,Keys.LeftControl,Keys.F9);UiFrame(context,Vector2.Zero,false);
                    var bindings=(HotkeyBindings)Get(Get(shell,"hotkeys"),"Bindings");NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return !bindings.Busy;});
                    Require(bindings.CompletionSucceeded && bindings.Get("combat.quick-switch").MainKey==(int)Keys.F9,"real shared binding capture/save succeeds");Image("binding");PopupClick(context,popup,"Close");
                }
                var whipField=elements.Single(e=>Get(e,"Command").ToString()=="CombatWhipTagSlots");
                var whipOn=elements.Single(e=>Get(e,"Command").ToString()=="CombatWhipAutoSwitchOn");
                var player=Main.LocalPlayer;
                int savedSlots=player.maxTagEffects;
                float start=(float)Get(Get(whipOn,"Rect"),"X");
                try
                {
                    foreach(int count in new[]{1,4})
                    {
                        player.maxTagEffects=count;
                        UiFrame(context,Position(whipField),false);
                        Image("whip-tag-slots-"+count);
                        var current=((IEnumerable)Get(layout,"Elements")).Cast<object>().Single(e=>Get(e,"Command").ToString()=="CombatWhipAutoSwitchOn");
                        Require((float)Get(Get(current,"Rect"),"X")==start &&
                            (float)Get(Get(whipField,"Rect"),"Right")<=start,
                            "rendered whip capacity text keeps its field and adjacent switch geometry at "+size[2]+" percent");
                        var hint=Get(renderer,"HintLayout");
                        string shown=string.Concat(((IEnumerable)Get(hint,"Lines")).Cast<object>().Select(e=>(string)Get(e,"Text")));
                        Require((bool)Get(hint,"Visible") && shown.StartsWith("默认 1",StringComparison.Ordinal),
                            "real hover over the capacity field draws its own source hint");
                    }
                }
                finally{player.maxTagEffects=savedSlots;}
                var view=Get(layout,"Viewport");Vector2 inside=(Point(view)+new Vector2((float)Get(state,"X"),(float)Get(state,"Y")))*Main.UIScale;
                for(int i=0;i<30 && (float)Get(state,"Scroll")<(float)Get(layout,"MaxScroll");i++)UiFrame(context,inside,false,new Keys[0],-120);
                Image("bottom");var last=elements.Single(e=>Get(e,"Command").ToString()=="CombatWhipAutoSwitchOn");Click(context,Position(last));
                NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});Require(settings.Value.Enabled(CombatOptions.WhipAutoSwitchFeature),"bottom row remains actionable after real scroll/scale");
                NativeCombatCadenceChecks.Save(combat,new CombatOptions());Call(shell,"CloseAndSubmitPosition");UiFrame(context,Vector2.Zero,false);
                Vector2 Position(object element)
                {EnsureVisible(element);var viewport=Get(Get(state,"Layout"),"Viewport");return (Point(Get(element,"Rect"))+new Vector2((float)Get(state,"X")+(float)Get(viewport,"X"),(float)Get(state,"Y")+(float)Get(viewport,"Y")-(float)Get(state,"Scroll")))*Main.UIScale;}
                void EnsureVisible(object element){ScrollTo(context,state,element);}
                void Image(string name){graphics.Image(Path.Combine(output,"combat-"+name+"-"+size[0]+"-"+size[1]+"-"+size[2]+".png"),()=>Call(shell,"DrawLayer"),Main.UIScaleMatrix,size[0],size[1]);}
            }
            NativeCombatAimChecks.Initialize();World(context,graphics,output);
            NativeCombatImpactVisualChecks.Run(context,graphics,output);
            NativeCombatShapeVisualChecks.Run(context,graphics,output);
            NativeCombatAimUiChecks.Run(context,graphics,output);
            NativeExplosionRangeChecks.Visual(context,graphics,output);
            NativeExplosionRangeUiChecks.Run(context,graphics,output);
            Console.WriteLine("PASS G11A actual F5 rows/buttons, interval release/cancel/geometry, binding capture/save, original fonts and scroll at 50/100/150 percent.");
        }
        private static float CenterY(object element){var rect=Get(element,"Rect");return (float)Get(rect,"Y")+(float)Get(rect,"Height")/2;}
        private static void World(object context,ProbeGraphics graphics,string output)
        {
            var audit=new Harmony("JueMingR.Tests.CombatHudCloseout");
            using(var futureSteps=NativeCombatUsageChecks.ObserveDrawSteps())
            try
            {
            var host=Get(context,"CombatObservation");var layer=Get(host,"World");Set(host,"LayerStatus",Enum.Parse(Get(host,"LayerStatus").GetType(),"Ready"));
            var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
            foreach(var method in typeof(Utils).GetMethods(flags).Where(m=>m.Name=="DrawBorderString"))audit.Patch(method,prefix:new HarmonyMethod(typeof(NativeCombatVisualChecks),nameof(CountWorldText)));
            var solvers=host.GetType().Assembly.GetTypes().Where(t=>t.Namespace=="JueMingR.TerrariaHost.Combat" && t.Name.StartsWith("Host",StringComparison.Ordinal)).SelectMany(t=>t.GetMethods(flags|BindingFlags.DeclaredOnly)).Where(m=>m.Name=="Solve" || m.Name=="SolvePrepared" || m.Name=="PreparePlan").ToArray();
            Require(solvers.Length>0,"loaded candidate exposes the actual weapon preparation/solve observers");
            foreach(var method in solvers.Concat(typeof(AttackIntercept).GetMethods(flags).Where(m=>m.Name=="SolveCore")))audit.Patch(method,prefix:new HarmonyMethod(typeof(NativeCombatVisualChecks),nameof(CountWeaponSolve)));
            Main.screenWidth=960;Main.screenHeight=640;Main.UIScale=1;PlayerInput.CacheOriginalScreenDimensions();Main.screenPosition=new Vector2(300,300);Main.hideUI=false;Main.mapFullscreen=false;Main.dayTime=false;
            NativeCombatObservationChecks.Save(host,new ObservationOptions(collision:true,path:true));
            foreach(var n in Main.npc)n.active=false;var npc=Main.npc[0];npc.SetDefaults(2);npc.whoAmI=0;npc.active=true;npc.target=0;npc.position=new Vector2(480,440);npc.velocity=new Vector2(2,-1);npc.timeLeft=750;
            Main.LocalPlayer.position=new Vector2(650,640);UiFrame(context,Vector2.Zero,false);NativeCombatObservationChecks.Fresh(context,host);
            AwaitPath();
            var shot=Main.projectile[10];shot.SetDefaults(632);shot.whoAmI=10;shot.active=true;shot.owner=0;shot.friendly=true;shot.damage=10;shot.position=new Vector2(-300,550);shot.velocity=Vector2.UnitX;shot.localAI[1]=1500;shot.scale=1;shot.Damage();
            int steps=NativeCombatUsageChecks.ObservedNpcSteps,solves=weaponSolveCalls,texts=worldTextCalls;Call(layer,"Prepare");
            var pixels=graphics.Pixels(()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);
            Require((int)Get(layer,"eventEnd")>0 && (int)Get(layer,"StrokeCount")>(int)Get(layer,"eventEnd"),"actual Draw submits both collision and selected future path strokes");
            // Ordinary display now has a mint rim and a bright core. Collision
            // still has its independent blue and must not satisfy this oracle.
            Require(pixels.Any(p=>p.A>0 && p.B>p.R+30 && p.B>p.G+15) &&
                pixels.Any(p=>p.A>0 && p.G>p.B+12 && p.B>p.R+32) &&
                pixels.Any(p=>p.A>0 && p.R>165 && p.G>p.R+10 && p.B>p.R+10),
                "actual collision blue and the mint route with light core reach the same frame");
            for(int i=0;i<100;i++)graphics.Pixels(()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);
            Require(NativeCombatUsageChecks.ObservedNpcSteps==steps && weaponSolveCalls==solves,"repeated actual draw cannot run NPC prediction or weapon preparation/solving");
            Require(worldTextCalls==texts,"normal Path+Collision Draw issues no former corner text calls");
            graphics.Image(Path.Combine(output,"observation-world.png"),()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);
            Main.LocalPlayer.gravDir=-1;Main.screenPosition+=new Vector2(70,30);Call(layer,"Prepare");graphics.Image(Path.Combine(output,"observation-world-inverted.png"),()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);Main.LocalPlayer.gravDir=1;
            npc.SetDefaults(371);npc.whoAmI=0;npc.active=true;npc.position=new Vector2(700,650);npc.target=0;npc.ai[3]=1;
            // The simulated client has received every tile of this controlled
            // world. Unknown sections must never be interpreted as air.
            int priorMode=Main.netMode;var priorSections=Main.sectionManager;
            try{Main.netMode=1;
                Main.sectionManager=new WorldSections(Netplay.GetSectionX(Main.maxTilesX-1)+1,Netplay.GetSectionY(Main.maxTilesY-1)+1);
                Main.sectionManager.SetAllSectionsLoaded();
                NativeCombatObservationChecks.Fresh(context,host);AwaitPath();Call(layer,"Prepare");var path=(NpcTrajectory)Get(host,"DisplayPath");
                var assumptions=PredictionAssumption.HeldPlayerControls|PredictionAssumption.RandomRepresentative|PredictionAssumption.NetworkObservation;
                Require(path!=null && path.Count>1 && (path.Assumptions&assumptions)==assumptions,"published real path retains random, network and player-continuation assumptions without an HUD string");
                // A two-point stopped prefix isolates the display boundary;
                // it does not claim a new NPC prediction or mutate the cache.
                var stopped=new NpcTrajectory(path.Identity,path.SampleTick,path.Version,path.Assumptions,PredictionStop.RandomDecision,new[]{path[0],path[1]},2,path.Strategy,path.RelationVersion,path.Quality);
                Set(host,"displayPath",stopped);try{Call(layer,"Prepare");texts=worldTextCalls;pixels=graphics.Pixels(()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);Require(stopped.Stop==PredictionStop.RandomDecision && (int)Get(layer,"StrokeCount")>(int)Get(layer,"eventEnd") && pixels.Any(p=>p.A>0) && worldTextCalls==texts,"truncated prefix keeps its true geometry/stop and issues no replacement text");}finally{Set(host,"displayPath",path);}
            }finally{Main.sectionManager=priorSections;Main.netMode=priorMode;}
            npc.active=false;NativeCombatObservationChecks.Fresh(context,host);Require(GetOptional(host,"DisplayPath")==null,"empty-route fixture has no display path");
            var geometry=Get(host,"Geometry");Call(geometry,"Clear");var pending=Call(geometry,"Event");Call(pending,"Rectangle",new Rectangle(500,500,30,30),0,false);Call(layer,"Prepare");texts=worldTextCalls;pixels=graphics.Pixels(()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);
            Require((bool)Get(pending,"Presented") && pixels.Any(p=>p.A>0) && worldTextCalls==texts,"no-route Draw retains real collision pixels/event receipt and issues no replacement text");
            NativeCombatObservationChecks.Save(host,new ObservationOptions());Call(layer,"Prepare");texts=worldTextCalls;steps=NativeCombatUsageChecks.ObservedNpcSteps;solves=weaponSolveCalls;pixels=graphics.Pixels(()=>Call(layer,"Draw"),Main.GameViewMatrix.ZoomMatrix);
            Require((int)Get(layer,"StrokeCount")==0 && pixels.All(p=>p.A==0) && worldTextCalls==texts && NativeCombatUsageChecks.ObservedNpcSteps==steps && weaponSolveCalls==solves,"display OFF clears actual geometry/text and Draw starts no prediction/weapon solve");
            void AwaitPath()
            {
                // A cold optional2ms admission may publish no path. Rendering
                // starts only after an actual later normal five-GUC admission;
                // this bounds recovery, without a larger budget or fake path.
                for(int updates=0;GetOptional(host,"DisplayPath")==null && updates<15;updates++)
                {npc.UpdateNPC(npc.whoAmI);NativeCombatObservationChecks.Fresh(context,host);}
                Console.WriteLine("VISUAL route type="+npc.type+" active="+npc.active+" selected="+Get(Get(host,"Selection"),"HasTarget")+" visible="+(GetOptional(host,"DisplayPath")!=null)+" stop="+Get(Get(host,"Prediction"),"outcomeStop"));
            }
            }
            finally{audit.UnpatchAll(audit.Id);}
        }
        private static void ScrollTo(object context,object state,object element)
        {
            var rect=Get(element,"Rect");float y=(float)Get(rect,"Y"),h=(float)Get(rect,"Height");var view=Get(Get(state,"Layout"),"Viewport");
            for(int i=0;i<80;i++)
            {
                float scroll=(float)Get(state,"Scroll"),height=(float)Get(view,"Height");if(y>=scroll && y+h<=scroll+height)return;
                var inside=(Point(view)+new Vector2((float)Get(state,"X"),(float)Get(state,"Y")))*Main.UIScale;
                UiFrame(context,inside,false,new Keys[0],y<scroll?120:-120);
            }
            Require(false,"real wheel must reveal "+Get(element,"Command"));
        }
        private static void Observation(object context,ProbeGraphics graphics,string output,int[] size)
        {
            var shell=Get(context,"Shell");var state=Get(shell,"State");var host=Get(context,"CombatObservation");var settings=(ObservationSettings)Get(host,"Settings");var drag=Get(shell,"CombatRadius");
            NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});
            var elements=((IEnumerable)Get(Get(state,"Layout"),"Elements")).Cast<object>().ToArray();
            object Find(string command){return ((IEnumerable)Get(Get(state,"Layout"),"Elements")).Cast<object>().Single(e=>Get(e,"Command").ToString()==command);}
            Vector2 Position(object e){ScrollTo(context,state,e);var v=Get(Get(state,"Layout"),"Viewport");return (Point(Get(e,"Rect"))+new Vector2((float)Get(state,"X")+(float)Get(v,"X"),(float)Get(state,"Y")+(float)Get(v,"Y")-(float)Get(state,"Scroll")))*Main.UIScale;}
            void Apply(string command){Click(context,Position(Find(command)));NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});Require(settings.CompletionSucceeded,"actual observation command saved: "+command);}
            Apply("ObservationAimOff");Require(!((IEnumerable)Get(Get(state,"Layout"),"Elements")).Cast<object>().Any(e=>Get(e,"Command").ToString()=="ObservationRadius"),"OFF removes settings geometry");
            Apply("ObservationAimOn");elements=((IEnumerable)Get(Get(state,"Layout"),"Elements")).Cast<object>().ToArray();
            Require(elements.Count(e=>(string)GetOptional(e,"Text")=="辅助瞄准设置")==1,"one real shared card");
            var title=elements.Single(e=>(string)GetOptional(e,"Text")=="辅助瞄准设置");
            var row=new[]{"ObservationPolicy","ObservationCenter","ObservationDummy","ObservationCritters","ObservationMarker","ObservationAimLock"}.Select(Find).ToArray();
            float right=(float)Get(Get(title,"Rect"),"Right");
            foreach(var button in row)
            {
                var rect=Get(button,"Rect");
                Require(Math.Abs(CenterY(title)-CenterY(button))<1 && (float)Get(rect,"X")>=right+4,"title and six settings share one compact row without overlap");
                right=(float)Get(rect,"Right");
            }
            var lockKey=elements.Single(e=>(string)GetOptional(e,"HotkeyTarget")=="combat.aim-lock");
            Require((float)Get(Get(lockKey,"Rect"),"X")==right && Math.Abs((float)Get(Get(lockKey,"Rect"),"Right")-514)<.001f && Math.Abs(CenterY(lockKey)-CenterY(title))<1,"actual binding entrance fits the last button");
            NativeCombatAimUiChecks.RequireKeyColumn(elements);
            var controls=Get(Get(shell,"renderer"),"CombatObservationControls");
            Color DummyColor()=>(Color)Call(controls,"Selected",Get(Find("ObservationDummy"),"Command"));
            Require(CenterY(Find("ObservationCollisionOn"))<CenterY(Find("CombatAutoClickOn")) && elements.Count(e=>Get(e,"Command").ToString()=="ObservationPathOn")==1,"public combat page has one ordinary Path row beside Collision");
            Apply("ObservationPolicy");Apply("ObservationCenter");Apply("ObservationDummy");Require(settings.Value.ClearLine && settings.Value.MouseCenter && settings.Value.Dummy && DummyColor()==Color.LightGreen,"shared choices actually persisted and dummy underline turned green");
            var field=Find("ObservationRadius");
            foreach(int value in new[]{0,25,50})
            {
                Position(field);UiFrame(context,Vector2.Zero,false);var track=Get(drag,"Track");
                Vector2 center=new Vector2((float)Get(track,"X")+(float)Get(track,"Width")*.5f,(float)Get(track,"Y")+7)*Main.UIScale;
                Vector2 at=new Vector2((float)Get(track,"X")+(float)Get(track,"Width")*value/50,(float)Get(track,"Y")+7)*Main.UIScale;
                long accepted=settings.AcceptedCommandId;UiFrame(context,center,true);for(int i=0;i<5;i++)UiFrame(context,at,true);
                Require((bool)Get(drag,"Captured") && settings.AcceptedCommandId==accepted,"radius held preview does not write");UiFrame(context,at,false);
                NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});Require(settings.Value.Radius==value && settings.AcceptedCommandId==accepted+1,"radius real release saves once");
            }
            Position(field);var current=Get(drag,"Track");var mid=new Vector2((float)Get(current,"X")+(float)Get(current,"Width")*.5f,(float)Get(current,"Y")+7)*Main.UIScale;long before=settings.AcceptedCommandId;
            UiFrame(context,mid,true);UiFrame(context,mid,true,Keys.Escape);UiFrame(context,mid,false);UiFrame(context,mid,false);
            Require(!(bool)Get(drag,"Captured") && settings.AcceptedCommandId==before,"radius Escape cancels without saving");
            UiFrame(context,mid,true);graphics.SetMouseFont(Terraria.GameContent.FontAssets.ItemStack.Value);UiFrame(context,mid,false);Require(settings.AcceptedCommandId==before,"radius font geometry replacement cancels stale press");graphics.SetMouseFont(graphics.Font);UiFrame(context,Vector2.Zero,false);
            Apply("ObservationCenter");Require(settings.Value.Radius==50,"changing center preserves mouse preference");
            Apply("ObservationCollisionOn");Apply("ObservationPathOn");Apply("ObservationCollisionOff");Require(!settings.Value.Collision && settings.Value.Path,"display switches are independent");
            Apply("ObservationPathOff");
            if(size[1]==760)
            {
                var bindings=(HotkeyBindings)Get(Get(shell,"hotkeys"),"Bindings");int k=0;
                foreach(string id in new[]{"combat.collision-display","combat.npc-path"})
                {
                    var key=elements.Single(e=>(string)GetOptional(e,"HotkeyTarget")==id);Vector2 at=Position(key);Click(context,at);Click(context,at);var popup=Get(shell,"HotkeyPopup");Require((string)Get(popup,"Target")==id,"own binding popup target");
                    PopupClick(context,popup,"Record");UiFrame(context,Vector2.Zero,false,Keys.LeftControl);UiFrame(context,Vector2.Zero,false,Keys.LeftControl,k==0?Keys.F7:Keys.F8);UiFrame(context,Vector2.Zero,false);
                    NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return !bindings.Busy;});Require(bindings.CompletionSucceeded && bindings.Get(id).MainKey==(int)(k++==0?Keys.F7:Keys.F8),"independent observation binding saved");PopupClick(context,popup,"Close");
                }
            }
            NativeCombatObservationChecks.Save(host,new ObservationOptions(false,false,false,false,false,25,false,true));UiFrame(context,Vector2.Zero,false);Position(Find("ObservationPolicy"));
            Require((string)Get(Find("ObservationPolicy"),"Text")=="最近优先" && (string)Get(Find("ObservationCenter"),"Text")=="玩家中心" && (string)Get(Find("ObservationDummy"),"Text")=="追踪人偶" && DummyColor()==Color.IndianRed,"actual cycle labels and dummy underline reflect committed values after reset");
            graphics.Image(Path.Combine(output,"observation-card-"+size[0]+"-"+size[1]+"-"+size[2]+".png"),()=>Call(shell,"DrawLayer"),Main.UIScaleMatrix,size[0],size[1]);
        }
    }
}
