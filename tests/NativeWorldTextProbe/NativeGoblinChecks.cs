using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Processing;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ReLogic.Content.Sources;
using Terraria.Localization;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeGoblinChecks
    {
        private const string Paused="当前物品没有勾选可获得的前缀，连续重铸已暂停。";
        internal static void Run(object context,ProbeGraphics graphics,string output,ProcessingSettings settings)
        {
            var original=Main.reforgeItem;var initial=settings.Value;
            var shell=Get(context,"Shell");var bindings=(HotkeyBindings)Get(Get(shell,"hotkeys"),"Bindings");
            var key=bindings.Get("processing.reforge");
            try{RunPanel(context,graphics,output,settings);}
            finally
            {
                Main.reforgeItem=original;Call(Get(shell,"goblin"),"Close");
                NativeReforgeChecks.Sample(Get(context,"Input"),false);
                NativeQuickItemChecks.Until(()=>{settings.Poll();bindings.Poll();return !settings.Busy && !bindings.Busy;});
                NativeProcessingUiChecks.Save(settings,initial);
                if(!Equals(key,bindings.Get("processing.reforge")))
                {
                    Require(bindings.TrySet("processing.reforge",key,null,out _,out var reason),"restore reforge binding "+reason);
                    NativeQuickItemChecks.Until(()=>{bindings.Poll();return !bindings.Busy;});
                }
            }
        }

        private static void RunPanel(object context,ProbeGraphics graphics,string output,ProcessingSettings settings)
        {
            var shell=Get(context,"Shell");var panel=Get(shell,"goblin");var input=Get(context,"Input");
            graphics.LoadItemTextures(new[]{98,120,121,218,1157,3389});
            var item=new Item(121);
            long money=NativeReforgeChecks.Total(Main.LocalPlayer);
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions());
            Action draw=()=>{Call(Main.instance,"DrawInventory");Call(panel,"Draw");};
            Action poll=()=>NativeQuickItemChecks.Until(()=>{settings.Poll();return !settings.Busy;});
            foreach(var size in new[]{new[]{1440,900,150},new[]{995,807,120},new[]{960,440,100},new[]{898,793,100}})
            {
                Main.reforgeItem=size[0]==1440?new Item():size[1]==440?new Item(53):item;
                Main.screenWidth=size[0];Main.screenHeight=size[1];PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=size[2]/100f;
                Require(Math.Abs(Main.UIScale-size[2]/100f)<.001f && Main.UIScaleMatrix.M11==Main.UIScale,"actual UI scale "+size[2]);
                NativeReforgeChecks.Sample(input,false,40,120);Main.mouseX=40;Main.mouseY=120;
                void Draw(string tag=null)
                {
                    if(tag==null)graphics.Pixels(draw,Main.UIScaleMatrix,size[0],size[1]);
                    else graphics.Image(Path.Combine(output,"processing-goblin-"+tag+".png"),draw,Main.UIScaleMatrix,size[0],size[1]);
                }
                Draw(size[0]==1440?"off":size[0].ToString());
                Require((bool)Get(panel,"ready"),"goblin button with closed F5");
                var cells=(Array)Get(panel,"cells");
                var folds=(Array)Get(panel,"folds");
                var toggle=Get(Get(panel,"toggle"),"Rect");
                float width=(float)Get(toggle,"Width"),labelWidth=(float)Get(Get(Get(panel,"toggle"),"TextSize"),"Width");
                Require((float)Get(toggle,"X")==50 && (float)Get(toggle,"Y")>325 && width-labelWidth<=21,"compact switch under the slot, below native hammer");
                int builds=(int)Get(panel,"LayoutBuilds");
                Draw();
                Require(builds==(int)Get(panel,"LayoutBuilds"),"idle inventory draw reuses measured cells");
                Action<Vector2,bool,int> step=(point,left,wheel)=>
                {
                    NativeToolsUiChecks.UiFrame(context,point*Main.UIScale,left,new Microsoft.Xna.Framework.Input.Keys[0],wheel);
                    Require(!Main.mouseLeft && PlayerInput.ScrollWheelDeltaForUI==0 && PlayerInput.ScrollWheelDelta==0,"shell consumes grid gestures before vanilla use");
                    Require((bool)Get(panel,"OwnsPointer") && (!left || (bool)Get(panel,"ConsumeLeft")) && (wheel==0 || (bool)Get(panel,"ConsumeWheel")),"grid input has one owner");
                };
                Action<int> click=id=>
                {
                    var rect=id>=cells.Length?folds.GetValue(id-cells.Length):Get(id==0?Get(panel,"toggle"):cells.GetValue(id),"Rect");
                    Require((float)Get(rect,"Width")>0,"clicked target is presented "+id);
                    var point=NativeToolsUiChecks.Point(rect);
                    step(point,false,0);step(point,true,0);step(point,false,0);
                };
                int[] shown()=>((int[])Get(panel,"visible")).Take((int)Get(panel,"count")).ToArray();
                int[] featured={81,15,4,59,60,57};
                var area=new Vector2(150,380);
                if(size[1]==440)
                {
                    Require(shown().SequenceEqual(new[]{65,72,68}),"only the accessory row remains");
                    click(cells.Length+5);Draw();
                    Require((int)Get(panel,"rows")==2,"short viewport exposes two complete expanded rows");
                    step(area,false,-24000);Draw("short-end");
                    Require(shown().Contains(67) && (float)Get(Get(panel,"grid"),"Bottom")<=440,"last expanded accessory reachable without clipped controls");
                    click(cells.Length+5);Draw();
                    Require(shown().SequenceEqual(new[]{65,72,68}) && (int)Get(panel,"top")==0,"collapse from inside the section restores the first row");
                    click(cells.Length+5);Draw();step(area,false,-24000);Draw();
                    Main.reforgeItem=new Item(3389);Draw("short-swap");
                    Require(shown().SequenceEqual(new[]{81,59,60,57}) && (int)Get(panel,"top")==0,"swap discards stale scroll and folds");
                    continue;
                }
                if(size[0]!=1440)
                {
                    Require(shown().SequenceEqual(featured),"sword and general rows visible without scrolling");
                    click(81);click(81);poll();
                    continue;
                }
                Require(shown().Length==0 && (int)Get(panel,"CatalogBuilds")==0 && !(bool)Call(panel,"Claims",area),"off state skips catalog and hit area");
                NativeToolsUiChecks.UiFrame(context,area*Main.UIScale,false,Array.Empty<Keys>(),120);
                Require(!(bool)Get(panel,"OwnsPointer") && PlayerInput.ScrollWheelDeltaForUI==120,"off state releases wheel and hover");
                bool SwitchColor(Color color)=>graphics.Pixels(()=>Call(panel,"Draw"),Main.UIScaleMatrix,size[0],size[1]).Contains(color);
                Require(SwitchColor(Color.IndianRed),"closed switch paints red");
                click(0);poll();Draw("empty");
                Require(settings.Value.Enabled && shown().Length==0 && !(bool)Call(panel,"Claims",area) && SwitchColor(Color.LightGreen),
                    "empty slot keeps the enabled green switch without the old hit area");
                NativeToolsUiChecks.UiFrame(context,area*Main.UIScale,false,Array.Empty<Keys>(),120);
                Require(!(bool)Get(panel,"OwnsPointer") && PlayerInput.ScrollWheelDeltaForUI==120,"empty slot releases wheel and hover");
                Main.reforgeItem=item;Draw("1440");
                Require(shown().SequenceEqual(featured) && (float)Get(Get(panel,"grid"),"Width")<300 && (float)Get(Get(panel,"grid"),"Height")<100,"compact first three obtainable choices per group");
                var hints=(string[])Get(panel,"tips");
                Require((string)Get(cells.GetValue(81),"Text")=="传奇" && cells.GetValue(84)==null && hints[81].Contains("泰拉悠悠球") &&
                    hints[56].Contains("-20%") && hints[93].Contains("-25%") && hints[20]!=hints[43] && hints[42]!=hints[76] && hints[18]!=hints[75],"shared names are explained without raw IDs");
                click(81);click(81);click(81);
                // No single item shows the full catalog. Exercise every actual
                // button through a native family with sufficient base stats.
                var seen=new HashSet<int>();
                foreach(int type in new[]{121,120,218,1157,53})
                {
                    Main.reforgeItem=new Item(type);Draw();
                    for(int i=0;i<folds.Length;i++)
                    {
                        if((float)Get(folds.GetValue(i),"Width")==0)continue;
                        click(cells.Length+i);Draw();
                        seen.UnionWith(shown());
                        if(i==3){click(97);poll();Draw("expanded");}
                        if((int)Get(panel,"top")<(int)Get(panel,"maxTop"))
                        {
                            step(area,false,-120);Draw();seen.UnionWith(shown());
                        }
                        click(cells.Length+i);Draw();
                        if(i==3){step(NativeToolsUiChecks.Point(folds.GetValue(i)),false,0);Draw("fold-hover");
                            Require(((string)Get(Get(panel,"hint"),"text")).Contains("已选 1 项"),"collapsed summon target remains counted");}
                    }
                }
                Require(seen.SetEquals(Enumerable.Range(1,97).Except(new[]{84})),"disclosures across five item families reach all 96 buttons");
                Require(settings.Ready && settings.Value.Prefixes.OrderBy(i=>i).SequenceEqual(new[]{81,84,97}) && NativeReforgeChecks.Total(Main.LocalPlayer)==money,"rapid choices and folds keep all targets and never pay");
                Main.reforgeItem=new Item(98);Draw();
                step(NativeToolsUiChecks.Point(toggle),false,0);Draw("filtered");
                Require(((string)Get(Get(panel,"hint"),"text")).Contains(Paused),"filtered selection explains why continuous rolling is paused");
                var same=NativeToolsUiChecks.Point(Get(cells.GetValue(17),"Rect"));
                step(same,true,0);Main.reforgeItem=new Item(98);
                Require(!(bool)Call(panel,"Claims",same),"old grid no longer claims a fresh press before repaint");
                step(same,true,0);Draw();step(same,false,0);poll();
                Require(!settings.Value.Prefixes.Contains(17),"same-type swap retires the old click and consumes the held tail");
                step(same,true,0);Main.reforgeItem=new Item();Draw();
                Require(!(bool)Get(Get(panel,"hint"),"Visible") && !(bool)Call(panel,"Claims",same),"emptying retires old hover and hit regions");
                step(same,true,0);step(same,false,0);
                Main.reforgeItem=item;
                NativeToolsUiChecks.UiFrame(context,new Vector2(40,120),false);
                Draw("selected");
                int catalogs=(int)Get(panel,"CatalogBuilds"),value=item.value;
                builds=(int)Get(panel,"LayoutBuilds");
                var owner=Get(Get(context,"Processing"),"Reforge");
                var firstCell=cells.GetValue(81);
                long fee=(long)Get(owner,"quote");
                try
                {
                    item.value+=300;
                    graphics.Pixels(draw,Main.UIScaleMatrix,size[0],size[1]);
                    Require(fee>0 && fee+100==(long)Get(owner,"quote"),"changed item value updates native fee");
                    Require(catalogs==(int)Get(panel,"CatalogBuilds") && builds==(int)Get(panel,"LayoutBuilds") && ReferenceEquals(firstCell,cells.GetValue(81)),"two real quotes with unchanged grid geometry reuse catalog, measurements and buttons");
                }
                finally{item.value=value;}
                graphics.Pixels(draw,Main.UIScaleMatrix,size[0],size[1]);
                var start=NativeToolsUiChecks.Point(Get(cells.GetValue(81),"Rect"));
                var keyboard=PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard];
                var inventory=keyboard.KeyStatus["Inventory"];
                try
                {
                    keyboard.KeyStatus["Inventory"]=new List<string>{"I","Mouse1","Mouse2"};
                    var outside=new Vector2(40,120);
                    // UiFrame injects the merged sample. Present a physical
                    // release before switching to the pre-mapping test path.
                    Frame(outside,0,false,false);
                    Frame(outside,1,false,true);Frame(outside,0,false,false);
                    Frame(start,0,true,true);
                    Frame(NativeToolsUiChecks.Point(Get(Get(panel,"toggle"),"Rect")),0,true,true);
                    Frame(start,2,false,false);Frame(start,0,false,false);
                    Frame(start,1,false,false);
                    Frame(start,1,true,true);
                    Frame(new Vector2(120,310),1,false,false);
                    Main.mouseX=120;Main.mouseY=310;Main.mouseLeftRelease=true;
                    graphics.Pixels(draw,Main.UIScaleMatrix,size[0],size[1]);
                    Frame(new Vector2(120,310),0,false,false);
                }
                finally{keyboard.KeyStatus["Inventory"]=inventory;}
                Require(NativeReforgeChecks.Total(Main.LocalPlayer)==money && Main.reforgeItem.prefix==0,"drag onto hammer is not a paid press");
                step(start,false,0);Draw("hover");
                click(cells.Length);Draw();
                click(0);poll();Draw("off-item");
                Require(shown().Length==0 && !(bool)Call(panel,"Claims",start) && !settings.Value.Enabled,"turning off hides every old candidate and releases its region");
                click(0);poll();Draw();
                Require(shown().SequenceEqual(featured) && settings.Value.Prefixes.OrderBy(i=>i).SequenceEqual(new[]{81,84,97}) && NativeReforgeChecks.Total(Main.LocalPlayer)==money,"reenabling retains hidden choices, resets folds and never pays");
                var bindings=(HotkeyBindings)Get(Get(shell,"hotkeys"),"Bindings");
                Require(HotkeyChord.TryParse("J",out var chord,out var reason) && bindings.TrySet("processing.reforge",chord,null,out _,out reason),"isolated reforge hotkey "+reason);
                NativeQuickItemChecks.Until(()=>{bindings.Poll();return !bindings.Busy;});
                var free=new Vector2(990,720);
                NativeToolsUiChecks.UiFrame(context,free,false);
                // This fixture calls DrawInventory without the outer Main draw
                // which clears mouseInterface after a native hover. Retire the
                // previous hammer hover on this free-pointer sample.
                Main.LocalPlayer.lastMouseInterface=Main.LocalPlayer.mouseInterface;Main.LocalPlayer.mouseInterface=false;
                NativeToolsUiChecks.UiFrame(context,free,false,Keys.J);poll();Draw();
                Require(!settings.Value.Enabled && shown().Length==0 && !(bool)Call(panel,"Claims",start),"keyboard switch closes grid and retires old hit regions, dispatch="+Get(shell,"dispatchGameplay")+" enabled="+settings.Value.Enabled);
                NativeToolsUiChecks.UiFrame(context,start*Main.UIScale,false);
                NativeToolsUiChecks.UiFrame(context,start*Main.UIScale,false,Keys.J);poll();Draw();
                Require(settings.Value.Enabled && shown().SequenceEqual(featured) && NativeReforgeChecks.Total(Main.LocalPlayer)==money,"released region accepts keyboard enable without click-through");
                NativeToolsUiChecks.UiFrame(context,free,false);

                CheckPack(panel,settings,start,click,poll,step,Draw,output);

                void Frame(Vector2 point,int button,bool keys,bool expectInventory)
                {
                    point*=Main.UIScale;
                    Call(input,"BeginUpdate");Call(shell,"BeforeInput");
                    PlayerInput.MouseInfo=new MouseState((int)point.X,(int)point.Y,0,button==1?ButtonState.Pressed:ButtonState.Released,ButtonState.Released,button==2?ButtonState.Pressed:ButtonState.Released,ButtonState.Released,ButtonState.Released);
                    var tokens=new List<string>();if(button!=0)tokens.Add("Mouse"+button);
                    PlayerInput.Triggers.Reset();Call(input,"AfterNativeMouse",tokens);
                    if(keys){tokens.Add("I");tokens.Add("W");}
                    foreach(string key in tokens)keyboard.Processkey(PlayerInput.Triggers.Current,key,InputMode.Keyboard);
                    PlayerInput.Triggers.Update();
                    Main.mouseX=(int)point.X;Main.mouseY=(int)point.Y;
                    Main.mouseLeft=PlayerInput.Triggers.Current.MouseLeft;Main.mouseRight=PlayerInput.Triggers.Current.MouseRight;
                    Main.keyState=keys?new KeyboardState(Keys.I,Keys.W):new KeyboardState();
                    Call(input,"AfterMapping");Call(input,"AfterKeyboardRefresh");
                    Call(shell,"ProcessInput");Call(context,"UpdateRuntime");Call(context,"UpdateShell");
                    Require(!(bool)Get(shell,"Failed") && PlayerInput.Triggers.Current.Inventory==expectInventory && PlayerInput.Triggers.Current.Up==keys && Main.keyState.IsKeyDown(Keys.W)==keys,"independent keyboard actions survive hover and click, UI mouse sources cannot open Inventory at "+point+" button="+button+" tokens="+string.Join(",",tokens)+" Inventory="+PlayerInput.Triggers.Current.Inventory+" Up="+PlayerInput.Triggers.Current.Up+" W="+Main.keyState.IsKeyDown(Keys.W));
                }
            }
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{"旧名称甲","旧名称乙","旧名称丙"}));
            NativeToolsUiChecks.UiFrame(context,NativeToolsUiChecks.Point(Get(Get(panel,"toggle"),"Rect")),false);
            graphics.Image(Path.Combine(output,"processing-goblin-legacy.png"),draw,Main.UIScaleMatrix,Main.screenWidth,Main.screenHeight);
            Require(((string)Get(Get(panel,"hint"),"text")).Contains("3 项") && settings.Value.Names.Count==3,"switch hover identifies multiple retained names");
            Console.WriteLine("PASS Goblin: empty/off switch, 96 choices across five families, swap cancellation, short viewport, pack reload, independent mouse and key gestures, no drag payment, native quotes reuse cells, legacy count.");
        }
        // Use the fixture's real ReLogic CPU font with synthetic metrics.
        // This checks preparation and hit testing only, never the GPU result.
        internal static void Catalog(object context,ProcessingSettings settings)
        {
            var manager=LanguageManager.Instance;
            var host=Get(context,"Processing");
            var panel=Activator.CreateInstance(Get(Get(context,"Shell"),"goblin").GetType(),BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{host},null);
            var culture=Language.ActiveCulture;
            var original=Main.reforgeItem;var initial=settings.Value;
            int width=Main.screenWidth,height=Main.screenHeight;
            float scale=Main.UIScale;
            try
            {
                Main.screenWidth=1440;Main.screenHeight=900;PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=1.5f;
                manager.SetLanguage("zh-Hans");
                CheckFilteredLayout(panel,Get(host,"Reforge"),settings);
                NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,new[]{"悠悠球之王"}));
                Call(panel,"PrepareLayout");
                var cells=(Array)Get(panel,"cells");
                int measured=(int)Get(panel,"CatalogBuilds");
                LoadPack(Terraria.Program.SavePath);
                Call(panel,"PrepareLayout");
                Set(panel,"hover",81);Call(panel,"PrepareHint");
                var hint=Get(panel,"hint");
                Require((int)Get(panel,"CatalogBuilds")==measured+1 && ((string)Get(cells.GetValue(81),"Text")).EndsWith("…") &&
                    ((string)Get(hint,"text")).Contains(LongName) && ((string)Get(hint,"text")).Contains("悠悠球之王") && (bool)Get(hint,"Visible"),
                    "native same-culture pack changes measured names and both full spellings in hover");
                Require(((ProcessingOptions)Get(panel,"selection")).Prefixes.OrderBy(i=>i).SequenceEqual(new[]{81,84}),"newly recognized legacy yoyo name maps both IDs");
                manager.UseSources(new List<IContentSource>());Call(panel,"PrepareLayout");
                Require((string)Get(cells.GetValue(81),"Text")=="传奇" && ((ProcessingOptions)Get(panel,"selection")).Prefixes.Count==2 &&
                    settings.Value.Names.Single()=="悠悠球之王","pack removal keeps identified selection and never saves on read");
                Console.WriteLine("PASS Goblin CPU: filtered rows, disabled/empty costs, fold summaries, layout reuse, real same-language pack load and removal, ellipsis and dual Legendary hint. Synthetic metrics, no Draw.");
            }
            finally
            {
                manager.UseSources(new List<IContentSource>());manager.SetLanguage(culture);
                Main.screenWidth=width;Main.screenHeight=height;PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=scale;
                Main.reforgeItem=original;Call(panel,"Close");
                NativeProcessingUiChecks.Save(settings,initial);
            }
        }
        private static void CheckFilteredLayout(object panel,object owner,ProcessingSettings settings)
        {
            var cells=(Array)Get(panel,"cells");var folds=(Array)Get(panel,"folds");var headings=(Array)Get(panel,"headings");
            int builds()=>(int)Get(owner,"AvailabilityBuilds");
            int layouts()=>(int)Get(panel,"LayoutBuilds");
            int[] shown()=>((int[])Get(panel,"visible")).Take((int)Get(panel,"count")).ToArray();
            string hover(int id)
            {
                Set(panel,"hover",id);Call(panel,"PrepareHint");
                Require((bool)Get(Get(panel,"hint"),"Visible"),"visible hint "+id);
                return (string)Get(Get(panel,"hint"),"text");
            }
            int initial=builds();
            Main.reforgeItem=new Item(98);
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions());
            Call(panel,"PrepareLayout");
            Require(shown().Length==0 && !hover(0).Contains(Paused),"disabled with an item has no candidates or pause notice");
            Main.reforgeItem=new Item();
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true));
            Call(panel,"PrepareLayout");
            Require(shown().Length==0 && !hover(0).Contains(Paused) && builds()==initial && (int)Get(panel,"CatalogBuilds")==0,
                "disabled and empty slots skip filtering and catalog measurement");
            Main.reforgeItem=new Item(98);Call(panel,"PrepareLayout");
            // The Minishark's zero knockback and rounded damage/speed exclude
            // several native ranged/general candidates, including 82/20/59/57.
            Require(shown().SequenceEqual(new[]{17,16,18,60,44,42}) && hover(0).Contains(Paused),"unselected Minishark compacts both groups before folding");
            Require(builds()==initial+1 && (int)Get(panel,"CatalogBuilds")==1,"one snapshot and one catalog for the first real item");
            foreach(int id in shown())
                Require((int)Call(panel,"Hit",NativeToolsUiChecks.Point(Get(cells.GetValue(id),"Rect")))==id,"filtered cell hit "+id);
            for(int i=0;i<6;i++)
            {
                bool present=i==1 || i==4;
                Require(((float)Get(headings.GetValue(i),"Width")>0)==present && ((float)Get(folds.GetValue(i),"Width")>0)==present,
                    "empty group has neither heading nor fold "+i);
                if(present)Require((int)Call(panel,"Hit",NativeToolsUiChecks.Point(folds.GetValue(i)))==cells.Length+i,"fold hit "+i);
            }
            var oldFold=NativeToolsUiChecks.Point(folds.GetValue(1));
            int before=layouts();
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,prefixes:new[]{20,21,59}));
            Call(panel,"PrepareLayout");
            Require(hover(0).Contains(Paused) && !hover(cells.Length+1).Contains("已选"),"filtered targets neither unpause nor count as folded");
            NativeProcessingUiChecks.Save(settings,new ProcessingOptions(true,prefixes:new[]{20,21,59,25}));
            Call(panel,"PrepareLayout");
            Require(!hover(0).Contains(Paused) && hover(cells.Length+1).Contains("已选 1 项"),"only a folded obtainable target counts and enables repeat");
            for(int i=0;i<120;i++){Call(panel,"PrepareLayout");hover(17);}
            Require(layouts()==before && builds()==initial+1 && (int)Get(panel,"CatalogBuilds")==1,"selection and idle hover reuse geometry, stats and names");
            Main.reforgeItem=new Item(3389);Call(panel,"PrepareLayout");
            Require(shown().SequenceEqual(new[]{81,59,60,57}) && cells.GetValue(84)==null && (float)Get(headings.GetValue(0),"Width")>0 &&
                (float)Get(folds.GetValue(0),"Width")==0 && (int)Call(panel,"Hit",oldFold)==-1,"one Legendary button retains the title but no triangle or stale hit");
            Require(builds()==initial+2 && layouts()==before+1 && (int)Get(panel,"CatalogBuilds")==1,"swap rebuilds only stats and the projected grid");
        }
        private const string LongName="非常非常长的自定义剑鞭前缀全称";
        private static void LoadPack(string output)
        {
            var root=Path.Combine(output,"prefix-pack");
            var dir=Directory.CreateDirectory(Path.Combine(root,"Localization","zh-Hans"));
            File.WriteAllText(Path.Combine(dir.FullName,"Items.json"),"{\"Prefix\":{\"Legendary\":\""+LongName+"\",\"Legendary2\":\"悠悠球之王\",\"Rapid\":\"同名\",\"Deadly\":\"同名\"}}");
            LanguageManager.Instance.UseSources(new List<IContentSource>{new FileSystemContentSource(root)});
        }
        private static void CheckPack(object panel,ProcessingSettings settings,Vector2 start,Action<int> click,Action poll,
            Action<Vector2,bool,int> step,Action<string> draw,string output)
        {
            var manager=LanguageManager.Instance;
            int measured=(int)Get(panel,"CatalogBuilds");
            var cells=(Array)Get(panel,"cells");
            try
            {
                step(start,true,0);
                LoadPack(output);
                draw(null);step(start,false,0);draw("pack");
                string text=(string)Get(Get(panel,"hint"),"text");
                Require((int)Get(panel,"CatalogBuilds")==measured+1 && ((string)Get(cells.GetValue(81),"Text")).EndsWith("…") &&
                    (float)Get(cells.GetValue(81),"TextScale")>=.65f && text.Contains(LongName) && text.Contains("悠悠球之王") &&
                    settings.Selection.Prefixes.Contains(81),"same-culture refresh remeasures, cancels old press and presents both full localized names");
                var sword=Main.reforgeItem;
                click(81);Main.reforgeItem=new Item(120);draw(null);click(20);poll();
                Require(settings.Value.Prefixes.OrderBy(i=>i).SequenceEqual(new[]{20,97}) && Lang.prefix[17].Value==Lang.prefix[20].Value,"one Legendary button cancels both, unrelated renamed peers remain independent");
                click(20);Main.reforgeItem=sword;draw(null);click(81);poll();
            }
            finally{manager.UseSources(new List<IContentSource>());}
            draw(null);
            Require((int)Get(panel,"CatalogBuilds")==measured+2 && (string)Get(cells.GetValue(81),"Text")=="传奇" &&
                settings.Value.Prefixes.OrderBy(i=>i).SequenceEqual(new[]{81,84,97}),"removing pack restores names and keeps selected IDs");
        }
    }
}
