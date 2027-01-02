using System;
using System.Collections;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // The owner supplied this order independently of module registration order.
    internal static class NativePageCompositionChecks
    {
        // Exercise the existing ItemsPresentation against the actual composition
        // and original graphics assets. The historical synthetic receiver is not
        // an ABI substitute for this direct shared-renderer consumer.
        internal static void ItemsVisual(object context, ProbeGraphics graphics, string output)
        {
            var shell = Get(context, "Shell"); var state = Get(shell, "State");
            var renderer = Get(shell, "renderer"); var page = Get(shell, "items");
            try
            {
                Call(state, "Navigate", 0); Call(state, "RestoreVisible"); Call(renderer, "RefreshResources");
                var screen = new Vector2(Terraria.Main.screenWidth, Terraria.Main.screenHeight);
                Call(renderer, "Prepare", state, screen.X, screen.Y, 1f);
                Call(page, "Prepare", true, Matrix.Identity, screen); ItemsOrder(page);
                var types = ((IEnumerable)Get(page, "controls")).Cast<object>().Select(c => (int)Get(c, "Type")).Where(t => t > 0).Distinct().OrderBy(t => t).ToArray();
                Require(types.Length > 0, "the actual Items page exposes its existing nonempty sale cards");
                graphics.LoadItemTextures(types);
                Console.WriteLine("ITEMS original resource identities=" + string.Join(",", types));
                int builds = (int)Get(page, "LayoutBuildCount");
                for (int i = 0; i < 120; i++) Call(page, "Prepare", true, Matrix.Identity, screen);
                Require(builds == (int)Get(page, "LayoutBuildCount"), "stable real Items page prepares do not rebuild its controls");
                graphics.Image(Path.Combine(output, "items-current-native-page.png"), () =>
                {
                    Call(renderer, "Draw", state, Matrix.Identity, false, false);
                    var device = graphics.GraphicsDevice;
                    var scissor = device.ScissorRectangle; var raster = device.RasterizerState;
                    var blend = device.BlendState; var depth = device.DepthStencilState; var sampler = device.SamplerStates[0];
                    Call(page, "Draw", new object[] { null });
                    Require(device.ScissorRectangle == scissor && ReferenceEquals(device.RasterizerState, raster) &&
                        ReferenceEquals(device.BlendState, blend) && ReferenceEquals(device.DepthStencilState, depth) && ReferenceEquals(device.SamplerStates[0], sampler),
                        "the actual ItemsPresentation Draw restores the preexisting GPU state through the shared ItemsRenderer");
                }, Matrix.Identity, (int)screen.X, (int)screen.Y);
                NativePageCompositionPickerInputChecks.Visual(context,graphics,output);
                Console.WriteLine("PASS real ItemsPresentation native-resource Draw, original page order, 120 stable prepares and exact shared-renderer GPU-state restoration; no synthetic receiver or owner game execution.");
            }
            finally { Call(shell, "CloseAndSubmitPosition"); }
        }
        internal static void Run(object context)
        {
            var shell=Get(context,"Shell");var state=Get(shell,"State");var renderer=Get(shell,"renderer");var page=Get(shell,"items");
            NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return (bool)Call(Get(context,"Tools"),"Controls",0) && (bool)Call(Get(context,"Processing"),"Controls",2);});
            Call(state,"Navigate",0);Call(state,"RestoreVisible");Call(renderer,"RefreshResources");
            Call(renderer,"Prepare",state,1200f,1200f,1f);Call(page,"PrepareLayout",Microsoft.Xna.Framework.Matrix.Identity,new Microsoft.Xna.Framework.Vector2(1200,1200));ItemsOrder(page);
            Call(state,"Navigate",1);Call(renderer,"Prepare",state,1200f,1200f,1f);
            Action prepare=()=>Call(shell,"PrepareMisc",true,Microsoft.Xna.Framework.Matrix.Identity,new Microsoft.Xna.Framework.Vector2(1200,1200),false);
            prepare();MiscOrder(shell);prepare();
            var misc=Get(shell,"MiscUi");int builds=(int)Get(misc,"LayoutBuildCount");
            for(int i=0;i<30;i++)prepare();Require(builds==(int)Get(misc,"LayoutBuildCount"),"stable complete Misc composition does not rebuild migrated blocks");
            // FinalHint deliberately supplies a 960x760 input sample. Match
            // that real layout, then restore this composition fixture's size.
            SampleSize(state,960,760);NativeProcessingUiChecks.Prepare(context,960,760,1);NameHints(shell);SampleSize(state,1200,1200);Call(renderer,"Prepare",state,1200f,1200f,1f);prepare();
            Input(context, prepare);
            NativeHiddenEntryChecks.RevealForComposition(context);
            Call(state,"Navigate",1);Call(renderer,"Prepare",state,1200f,1200f,1f);prepare();MiscOrder(shell);
            NativeItemsHintChecks.Run(context);
            NativePageCompositionPickerInputChecks.Run(context);
            NativeTargetCancellationChecks.RunF5Consumers(context);
            NativeTargetOwnerChecks.SharedOwners(context);
            NativeActorGestureChecks.ToolbarConsumers(context);
            Call(shell,"CloseAndSubmitPosition");Console.WriteLine("PASS complete Items/Misc composition order, unchanged identities, final footer and stable layout work.");
        }
        private static void Input(object context, Action prepare)
        {
            var shell=Get(context,"Shell");var misc=Get(shell,"MiscUi");var host=Get(context,"Tools");
            var setting=((JueMingR.Features.Tools.ToolSettings[])Get(host,"Settings"))[0];
            var controls=NativeToolsUiChecks.Controls(misc);
            var expectedBindings=new System.Collections.Generic.List<string>{"tools.capture","tools.herbs","items.coin-deposit.toggle"};
            if(GetOptional(misc,"AfkRow")!=null)expectedBindings.Add("afk.toggle");
            expectedBindings.Add("instruments.guide"); expectedBindings.Add("instruments.library");
            if(GetOptional(shell,"Companions")!=null)expectedBindings.Add("companions.manage");
            Require(controls.Where(c=>Get(c,"Command").ToString()=="Hotkey").Select(c=>(string)Get(Get(c,"Element"),"HotkeyTarget"))
                .OrderBy(x=>x).SequenceEqual(expectedBindings.OrderBy(x=>x)),"migrated bindings retain exact original identities and the attached AFK action");
            var on=controls.Single(c=>Get(c,"Command").ToString()=="Tools" && (int)Get(c,"Argument")==1);
            var rect=Get(on,"Rect");var point=new Microsoft.Xna.Framework.Vector2((float)Get(rect,"X")+2,(float)Get(rect,"Y")+2);
            Action<bool,bool,bool> input=(left,current,focused)=>{NativeToolsUiChecks.Mouse(point,left);Call(misc,"ProcessInput",true,new Microsoft.Xna.Framework.Input.KeyboardState(),point,current,focused,false);};
            long command=setting.AcceptedCommandId;
            input(false,true,true);input(true,true,true);input(false,false,true);
            Require(setting.AcceptedCommandId==command,"stale page geometry cannot execute an armed command");
            prepare();input(false,true,true);input(true,true,true);input(false,true,false);
            Require(setting.AcceptedCommandId==command,"focus loss cancels the page command");
            prepare();input(false,true,true);input(true,true,true);input(false,true,true);
            NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !setting.Busy;});
            Require(setting.AcceptedCommandId==command+1 && setting.Value.Mode==1,"fresh actual page click dispatches exactly one capture command");
            prepare();var config=NativeToolsUiChecks.Controls(misc).Single(c=>Get(c,"Command").ToString()=="Tools" && (int)Get(c,"Argument")==3);
            rect=Get(config,"Rect");point=new Microsoft.Xna.Framework.Vector2((float)Get(rect,"X")+2,(float)Get(rect,"Y")+2);
            input(false,true,true);input(true,true,true);input(false,true,true);
            Require((bool)Get(Get(shell,"CaptureUi"),"Visible"),"actual page configuration dispatch reaches its owning popup");
            Call(Get(shell,"CaptureUi"),"Close");
        }
        private static void NameHints(object shell)
        {
            var elements=((IEnumerable)Get(Get(shell,"MiscUi"),"elements")).Cast<object>()
                .Concat(((IEnumerable)Get(Get(shell,"MiningUi"),"elements")).Cast<object>())
                .Concat(((IEnumerable)Get(Get(shell,"ReforgeUi"),"Parts")).Cast<object>().Select(p=>Get(p,"Element"))).ToArray();
            foreach(var expected in new[]{new[]{"自动重铸","按住原版锤子连续重铸，松手或命中勾选的前缀就停。一直未命中可能花光钱币。"},new[]{"自动挖矿","自动连续挖掘矿脉"},new[]{"自动捕捉","附近有小动物时自动挥网捕捉"},new[]{"自动收获","携带再生法杖自动收获草药"},new[]{"自动存钱","靠近个人银行时自动存钱，优先使用存钱罐"}})
            {
                var e=elements.Single(p=>GetOptional(p,"Description")!=null && (string)GetOptional(p,"Text")==expected[0]);
                Require((string)Get(Get(e,"Description"),"Text")==expected[1],"ordinary name source is the exact owner wording for "+expected[0]);
                NativeQuickUiChecks.FinalHint(shell,e,expected[1]);
            }
        }
        private static void SampleSize(object state,float width,float height)
        {
            var input=Activator.CreateInstance(state.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.F5Input"));
            foreach(var field in new[]{Tuple.Create("Width",(object)width),Tuple.Create("Height",(object)height),Tuple.Create("Scale",(object)1f),Tuple.Create("X",(object)(-10f)),Tuple.Create("Y",(object)(-10f)),Tuple.Create("Active",(object)true),Tuple.Create("Focused",(object)true)})Set(input,field.Item1,field.Item2);
            Call(state,"Update",input);
        }
        internal static void MiscOrder(object shell)
        {
            var labels=((IEnumerable)Get(Get(shell,"MiscUi"),"elements")).Cast<object>()
                .Concat(((IEnumerable)Get(Get(shell,"MiningUi"),"elements")).Cast<object>())
                .Concat(((IEnumerable)Get(Get(shell,"RecoveryUi"),"visible")).Cast<object>().Select(p=>Get(p,"Element")))
                .Concat(((IEnumerable)Get(Get(shell,"ReforgeUi"),"Parts")).Cast<object>().Select(p=>Get(p,"Element")))
                .Where(e=>GetOptional(e,"Description")!=null).OrderBy(e=>(float)Get(Get(e,"Rect"),"Y"))
                .Select(e=>(string)Get(e,"Text")).ToArray();
            var expected=new System.Collections.Generic.List<string>{"自动重铸","自动挖矿","自动捕捉","自动收获","自动存钱"};
            if(GetOptional(Get(shell,"MiscUi"),"AfkRow")!=null)expected.Add("挂机模式");
            if(GetOptional(Get(shell,"MiscUi"),"Guide")!=null)expected.Add("乐器音区");
            if(GetOptional(Get(shell,"MiscUi"),"library")!=null)expected.Add("自动演奏");
            if(GetOptional(shell,"Companions")!=null)expected.Add("AI 队友");
            expected.Add("自动收税");
            Require(labels.SequenceEqual(expected),
                "actual Misc feature order: "+string.Join(" > ",labels));
            var state=Get(shell,"State");var layout=Get(state,"Layout");
            var merchants=((IEnumerable)Get(layout,"Elements")).Cast<object>().Where(e=>(string)GetOptional(e,"Text")=="游商测试").ToArray();
            bool unlocked=(bool)Get(Get(shell,"hiddenAccess"),"IsUnlocked");
            Require(merchants.Length==(unlocked?1:0),"complete Misc includes merchant only after process unlock");
            float bottom=(float)Get(Get(shell,"RecoveryUi"),"ContentBottom");
            if(unlocked)Require((float)Get(Get(merchants[0],"Rect"),"Y")>=bottom,"merchant follows the complete tax block");
            else Require((float)Get(layout,"ContentHeight")==Math.Max(0,bottom-6),"Locked complete Misc leaves no hidden footer spacing");
        }
        internal static void ItemsOrder(object page)
        {
            var labels=((IEnumerable)Get(page,"elements")).Cast<object>()
                .Concat(((IEnumerable)Get(Get(page,"QuickPanel"),"visible")).Cast<object>().Select(p=>Get(p,"Element")))
                .Where(e=>GetOptional(e,"Description")!=null)
                .OrderBy(e=>(float)Get(Get(e,"Rect"),"Y"))
                .Select(e=>(string)Get(e,"Text")).ToArray();
            Require(labels.SequenceEqual(new[]{"快捷物品","自动堆叠","自动出售","自动丢弃","持续开袋","自动提炼","保持收藏","箱内收藏"}),
                "actual Items feature order and no migrated rows: "+string.Join(" > ",labels));
            var quick=Get(page,"QuickPanel");var logical=((IEnumerable)Get(quick,"logical")).Cast<object>().ToArray();
            var backgrounds=logical.Where(p=>Get(Get(p,"Element"),"Kind").ToString()=="Panel").ToArray();
            Require(backgrounds.Length==3,"quick items, inventory favorites and chest favorites each own a background");
            var first=Get(Get(backgrounds[0],"Element"),"Rect");var favorite=Get(Get(backgrounds[1],"Element"),"Rect");
            var chest=Get(Get(backgrounds[2],"Element"),"Rect");
            var rowStarts=(float[])Get(Get(page,"layout"),"RowY");
            var processing=(IEnumerable[])Get(Get(page,"ProcessingPanel"),"rows");
            var last=processing.Last().Cast<object>().Single(e=>Get(e,"Kind").ToString()=="Panel");
            Require((float)Get(first,"Bottom")+6==rowStarts[0] && (float)Get(favorite,"Y")>(float)Get(first,"Bottom") &&
                (float)Get(Get(last,"Rect"),"Bottom")+6==(float)Get(favorite,"Y") &&
                (float)Get(favorite,"Bottom")+6==(float)Get(chest,"Y") && (float)Get(chest,"Bottom")+6==(float)Get(quick,"Height"),
                "quick ends before stack and each independent favorite row follows the preceding panel with its six-pixel gap");
        }
    }
}
