using System;
using System.Collections;
using System.Linq;
using JueMingR.Features.Processing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeProcessingUiChecks
    {
        internal static void Run(object context)
        {
            ProcessingStateDecorations(context);
            var shell=Get(context,"Shell");var state=Get(shell,"State");var ui=Get(shell,"ReforgeUi");
            var settings=((ProcessingSettings[])Get(Get(context,"Processing"),"Settings"))[2];
            Main.mouseItem.TurnToAir();Main.reforgeItem.TurnToAir();Main.blockInput=false;PlayerInput.WritingText=false;
            Call(state,"Navigate",1);Call(state,"RestoreVisible");Call(Get(shell,"renderer"),"RefreshResources");
            Save(settings,new ProcessingOptions());Prepare(context,960,760,1);
            float height=(float)Get(ui,"Height");
            var key=Parts(ui).Single(p=>(int)Get(p,"Command")==6);
            NativeQuickUiChecks.FinalHint(shell,Get(key,"Element"),"双击设置功能开关快捷键");
            Save(settings,new ProcessingOptions(false,null,Enumerable.Range(1,97)));
            foreach(var size in new[]{new[]{960,760,100},new[]{1280,720,150},new[]{640,440,100}})
            {
                Call(state,"ScrollTo",0f);Prepare(context,size[0],size[1],size[2]/100f);
                var parts=Parts(ui);
                Require(height==(float)Get(ui,"Height") && parts.Select(p=>(int)Get(p,"Command")).Where(c=>c!=0).SequenceEqual(new[]{4,5,6}),"all prefixes leave just switch and key on misc");
                for(int i=0;i<120;i++)Prepare(context,size[0],size[1],size[2]/100f);
                Require(ReferenceEquals(parts[0],Parts(ui)[0]),"stationary misc row reuses geometry");
            }
            Prepare(context,960,760,1);
            var button=Get(Parts(ui).Single(p=>(int)Get(p,"Command")==4),"Element");var r=Get(button,"Rect");
            var pos=new Vector2((float)Get(r,"X")+4,(float)Get(r,"Y")+4);
            foreach(bool down in new[]{false,true,false})
            {
                NativeReforgeChecks.Sample(Get(context,"Input"),down);
                Call(ui,"ProcessInput",true,pos,true,true,false);
            }
            NativeQuickItemChecks.Until(()=>{settings.Poll();return !settings.Busy;});
            Require(settings.Value.Enabled && settings.Value.Prefixes.Count==97,"F5 enables without rebuilding the list from text");
            Call(state,"Close");Call(ui,"Suspend");
            NativeGoblinChecks.Catalog(context,settings);
            Save(settings,new ProcessingOptions());
            Console.WriteLine("PASS G08 UI: stable compact reforge switch with hotkey and full target retention.");
        }
        internal static void ProcessingStateDecorations(object context)
        {
            var host=Get(context,"Processing");var shell=Get(context,"Shell");var state=Get(shell,"State");var items=Get(shell,"items");var renderer=Get(shell,"renderer");
            var settings=(ProcessingSettings[])Get(host,"Settings");
            NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return settings.All(s=>s.Loaded && !s.Busy);});
            var original=settings.Take(2).Select(s=>s.Value).ToArray();
            // CPU fixtures use the same real layout/projection entry as the
            // existing Quick UI checks. Prepare also demands drawable textures;
            // its GPU resource refusal says nothing about these row semantics.
            Action prepare=()=>{Call(renderer,"Prepare",state,960f,760f,1f);Call(items,"PrepareLayout",Matrix.Identity,new Vector2(960,760));};
            Func<object[]> controls=()=>((IEnumerable)Get(items,"controls")).Cast<object>().ToArray();
            try
            {
                Call(state,"Navigate",0);Call(state,"RestoreVisible");Call(renderer,"RefreshResources");prepare();
                var extraction=((Array)Get(Get(items,"ProcessingPanel"),"rows")).GetValue(1);
                var order=((IEnumerable)extraction).Cast<object>().Where(e=>Get(e,"Kind").ToString()=="Button" || Get(e,"Kind").ToString()=="Hotkey").ToArray();
                Require(order.Length==4 && order.Take(3).Select(e=>(string)Get(e,"Text")).SequenceEqual(new[]{"配置","开启","关闭"}) &&
                    Get(order[3],"Kind").ToString()=="Hotkey","extraction has one configuration action left of the switch");
                Call(state,"ScrollTo",Math.Max(0,(float)Get(Get(order[0],"Rect"),"Y")-12));prepare();
                var configure=controls().Single(c=>Get(c,"Command").ToString()=="ConfigureExtraction");
                Require(!(bool)Get(configure,"Off") && !(bool)Get(configure,"Selected"),"configuration does not inherit switch decorations");
                Call(items,"Execute",configure);
                var grid=Get(shell,"CaptureUi");
                Call(shell,"PrepareExtractionWindow",Matrix.Identity,new Vector2(960,760),false);
                var labels=((Array)Get(grid,"buttons")).Cast<object>().Select(e=>(string)Get(e,"Text"));
                Require((bool)Get(grid,"Visible") && (bool)Get(grid,"Extraction") && labels.SequenceEqual(new[]{"泥沙块","雪泥块","沙漠化石","钓鱼垃圾","发光苔藓","臭臭","蜂巢","贝壳堆","黑曜石"}),
                    "extraction popup contains exactly nine material actions");
                var cells=(Array)Get(grid,"cells");
                Require((float)Get(Get(grid,"close"),"Bottom")<(float)Get(cells.GetValue(0),"Y") && (int)Get(grid,"Mask")==settings[1].Value.Materials,
                    "extraction has an independent close surface and reads the material mask even with the feature off");
                foreach(int index in new[]{0,3,4})
                {
                    var point=NativeToolsUiChecks.Point(cells.GetValue(index));
                    var hint=(string)Call(grid,"Hint",point.X,point.Y,null);
                    Require(hint.Contains("自动提炼") && hint.Contains(index==3?"旧鞋、海草、锡罐":index==4?"氦苔藓":"泥沙块"),
                        "material hover names the permitted action and the real inputs");
                }
                int builds=(int)Get(grid,"LayoutBuilds");
                for(int i=0;i<120;i++)Call(shell,"PrepareExtractionWindow",Matrix.Identity,new Vector2(960,760),false);
                Require((int)Get(grid,"LayoutBuilds")==builds,"stable extraction popup reuses layout");
                Call(grid,"Close");
                for(int row=0;row<2;row++)foreach(bool enabled in new[]{true,false})
                {
                    var rows=(Array)Get(Get(items,"ProcessingPanel"),"rows");
                    var button=((IEnumerable)rows.GetValue(row)).Cast<object>().First(e=>Get(e,"Kind").ToString()=="Button");
                    Call(state,"ScrollTo",Math.Max(0,(float)Get(Get(button,"Rect"),"Y")-12));prepare();
                    int argument=row*2+(enabled?1:0);
                    var target=controls().Single(c=>Get(c,"Command").ToString()=="Processing" && (int)Get(c,"Argument")==argument);
                    Call(items,"Execute",target);NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !settings[row].Busy;});prepare();
                    var selected=controls().Single(c=>Get(c,"Command").ToString()=="Processing" && (int)Get(c,"Argument")==argument);
                    Require(settings[row].Value.Enabled==enabled && (bool)Get(selected,"Selected") && (bool)Get(selected,"Off")==!enabled,
                        "real bag/extraction argument projects enabled and disabled state independently of row index");
                    Call(state,"Close");Call(items,"Suspend");Call(state,"RestoreVisible");prepare();
                    selected=controls().Single(c=>Get(c,"Command").ToString()=="Processing" && (int)Get(c,"Argument")==argument);
                    Require((bool)Get(selected,"Selected") && (bool)Get(selected,"Off")==!enabled,
                        "saved processing decoration survives close/reopen through the real Items presenter");
                }
                Call(state,"ScrollTo",((float[])Get(Get(items,"layout"),"RowY"))[0]);prepare();
                Require(controls().Any(c=>Get(c,"Command").ToString()=="Disable") && controls().Where(c=>Get(c,"Command").ToString()=="Disable").All(c=>(bool)Get(c,"Off")) &&
                    controls().Where(c=>Get(c,"Command").ToString()=="Add" || Get(c,"Command").ToString()=="Hotkey").All(c=>!(bool)Get(c,"Off")),
                    "original Items off commands and ordinary action/hotkey controls keep their distinct semantics");
            }
            finally
            {
                for(int i=0;i<2;i++)Save(settings[i],original[i]);
                Call(items,"Suspend");Call(state,"Navigate",1);Call(state,"RestoreVisible");
            }
        }

        internal static void Prepare(object context,float width,float height,float scale)
        {
            var shell=Get(context,"Shell");var state=Get(shell,"State");var recovery=Get(shell,"RecoveryUi");var ui=Get(shell,"ReforgeUi");var matrix=Matrix.CreateScale(scale);
            Call(Get(shell,"renderer"),"Prepare",state,width,height,scale);Call(shell,"PrepareMisc",true,matrix,new Vector2(width,height),false);
        }
        internal static object[] Parts(object ui){return ((IEnumerable)Get(ui,"Parts")).Cast<object>().ToArray();}
        internal static void Save(ProcessingSettings settings,ProcessingOptions value){Require(settings.Set(value),"processing save admitted");NativeQuickItemChecks.Until(()=>{settings.Poll();return !settings.Busy;});Require(settings.Ready,"processing save completed");}
    }
}
