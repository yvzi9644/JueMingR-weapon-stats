using System;
using System.Collections;
using System.IO;
using System.Linq;
using JueMingR.Features.Combat;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeToolsUiChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeExplosionRangeUiChecks
    {
        private const string Id = "combat.explosion-range";

        internal static void Run(object context, ProbeGraphics graphics, string output)
        {
            var shell = Get(context, "Shell");
            var state = Get(shell, "State");
            var layout = Get(state, "Layout");
            var host = Get(context, "CombatObservation");
            var settings = (ObservationSettings)Get(host, "Settings");
            var bindings = (HotkeyBindings)Get(Get(shell, "hotkeys"), "Bindings");
            var popup = Get(shell, "blastRangePopup");
            var input = Get(context, "Input");
            Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");
            Call(shell, "CloseAndSubmitPosition");
            NativeQuickItemChecks.Until(() => { UiFrame(context, Vector2.Zero, false); return settings.Ready && bindings.Loaded && !bindings.Busy; });
            var original = settings.Value;
            Require(bindings.Get(Id) == null, "explosion display has no default chord");
            NativeCombatObservationChecks.Save(host, new ObservationOptions(clearLine:true));
            try
            {
                Main.screenWidth = 960; Main.screenHeight = 760;
                PlayerInput.CacheOriginalScreenDimensions(); Main.UIScale = 1;
                UiFrame(context, Vector2.Zero, false);
                UiFrame(context, Vector2.Zero, false, Keys.F5);
                UiFrame(context, Vector2.Zero, false);
                Nav(context, 8);
                Call(state, "ScrollTo", 0f);
                UiFrame(context, Vector2.Zero, false);
                var key = Elements().Single(e => (string)GetOptional(e, "HotkeyTarget") == Id);
                var configure = Find("ObservationExplosionConfigure");
                var on = Find("ObservationExplosionOn");
                var off = Find("ObservationExplosionOff");
                Require(Position(Find("ObservationPathOn")).Y < Position(configure).Y &&
                    Position(configure).X < Position(on).X && Position(on).X < Position(off).X && Position(off).X < Position(key).X,
                    "combat row follows Path with Configure, On, Off and keyboard in order");
                Hint(Elements().Single(e => (string)GetOptional(e, "Text") == "爆炸范围显示"), "显示爆炸物的伤害范围和破坏范围。");
                Hint(key, "双击设置功能开关快捷键");
                Click(context, Position(configure));
                Require((bool)Get(popup, "Visible") && !settings.Value.ExplosionRange, "configuration opens independently of the master");
                var cells = ((IEnumerable)Get(popup, "cells")).Cast<object>().ToArray();
                Require((string)Get(Get(popup, "title"), "Text") == "爆炸范围显示 · 配置" &&
                    cells.Select(c => (string)Get(c, "Text")).SequenceEqual(new[]{"破坏范围", "伤害范围"}),
                    "the two real cells and title use the requested display names");
                Snapshot("explosion-on-on", true, true);
                var revision = settings.AcceptedCommandId;
                UiFrame(context, Cell(0), true);
                UiFrame(context, Cell(1), false);
                UiFrame(context, Cell(0), true);
                UiFrame(context, Cell(0), false, new Keys[0], -120);
                Require(revision == settings.AcceptedCommandId && (float)Get(state, "Scroll") == 0,
                    "moving off a press or scrolling on release cancels it and keeps the page still");
                UiFrame(context, Cell(0), true);
                for (int i=0; i<4; i++) UiFrame(context, Cell(0), true);
                UiFrame(context, Cell(0), false);
                WaitFor(revision+1);
                Require(!settings.Value.ExplosionTerrain && settings.Value.ExplosionDamage, "held click changes only terrain once");
                var count = (int)Get(layout, "MeasurementCount");
                for (int i=0; i<60; i++) UiFrame(context, Cell(i%2), false);
                Require((int)Get(layout, "MeasurementCount")==count && ReferenceEquals(cells[0], ((IList)Get(popup,"cells"))[0]),
                    "hover and one layer change reuse the actual page layout and popup cells");
                Snapshot("explosion-off-on", false, true);
                Click(context, Cell(1));
                WaitFor(revision+2);
                Click(context, Vector2.Transform(Point(Get(popup,"CloseRect")),Main.UIScaleMatrix));
                Require(!(bool)Get(popup,"Visible") && (bool)Get(state,"Visible") && !settings.Value.ExplosionRange &&
                    !settings.Value.ExplosionTerrain && !settings.Value.ExplosionDamage, "the header cross dismisses only the popup");
                Main.screenWidth = 1280; Main.screenHeight = 720;
                PlayerInput.CacheOriginalScreenDimensions(); Main.UIScale = 1.5f;
                UiFrame(context, Vector2.Zero, false);
                Click(context, Position(Find("ObservationExplosionConfigure")));
                Snapshot("explosion-off-off-150", false, false);
                UiFrame(context, Cell(1), false, Keys.Escape);
                UiFrame(context, Vector2.Zero, false);
                Require(!(bool)Get(popup,"Visible") && (bool)Get(state,"Visible"), "Escape cancels the popup before its page");
                Click(context, Position(Find("ObservationExplosionOn"))); WaitFor(revision+3);
                Require(settings.Value.ExplosionRange && !settings.Value.ExplosionTerrain && !settings.Value.ExplosionDamage &&
                    !settings.Value.Path && settings.Value.ClearLine, "the main switch preserves both disabled layers and adjacent preferences");
                Click(context, Position(Find("ObservationExplosionOff"))); WaitFor(revision+4);
                var keyPoint = Position(Elements().Single(e => (string)GetOptional(e,"HotkeyTarget")==Id));
                Click(context,keyPoint); Click(context,keyPoint);
                var editor=Get(shell,"HotkeyPopup");
                Require((bool)Get(editor,"Visible") && (string)Get(editor,"Target")==Id,"double click opens the explosion binding");
                PopupClick(context,editor,"Record");
                UiFrame(context,Vector2.Zero,false,Keys.LeftControl);
                UiFrame(context,Vector2.Zero,false,Keys.LeftControl,Keys.F6);
                UiFrame(context,Vector2.Zero,false);
                NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return !bindings.Busy && (long)Get(editor,"pendingCommand")==0;});
                Require(bindings.CompletionSucceeded && bindings.CompletionAction==Id && bindings.Get(Id)?.MainKey==(int)Keys.F6,
                    "the explosion chord committed through the existing editor");
                PopupClick(context,editor,"Close");
                Call(shell,"CloseAndSubmitPosition");
                NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready && !bindings.Busy &&
                    (bool)Get(input,"CanStartActions") && !(bool)Get(input,"HotkeyCapture") && !(bool)Get(input,"HotkeyPointerOwned") &&
                    !((HotkeyInput)Get(input,"Hotkeys")).HasSuppressedKeys && !(bool)Get(shell,"OwnsPointer") && !Main.LocalPlayer.mouseInterface;});
                for (int i=0;i<4;i++) UiFrame(context,Vector2.Zero,false,Keys.LeftControl,Keys.F6);
                UiFrame(context,Vector2.Zero,false);
                WaitFor(revision+5);
                Require(settings.Value.ExplosionRange && !settings.Value.ExplosionTerrain && !settings.Value.ExplosionDamage &&
                    settings.Value.ClearLine && !settings.Value.Path && !settings.Value.Aim,
                    "one physical chord toggles the master only, independently of prediction and aim");
            }
            finally
            {
                Call(shell,"CloseAndSubmitPosition");
                if (bindings.Get(Id)!=null && !bindings.Busy)
                {
                    Require(bindings.TrySet(Id,null,null,out long command,out string reason),"clear isolated test chord: "+reason);
                    NativeQuickItemChecks.Until(()=>{bindings.Poll();return !bindings.Busy;});
                    Require(bindings.CompletionId==command && bindings.CompletionSucceeded,"isolated chord removed");
                }
                NativeCombatObservationChecks.Save(host,original);
            }

            object[] Elements() => ((IEnumerable)Get(layout,"Elements")).Cast<object>().ToArray();
            object Find(string name) => Elements().Single(e=>Get(e,"Command").ToString()==name);
            Vector2 Position(object e)
            {
                object v=Get(layout,"Viewport");
                var origin=new Vector2((float)Get(state,"X")+(float)Get(v,"X"),(float)Get(state,"Y")+(float)Get(v,"Y")-(float)Get(state,"Scroll"));
                return Vector2.Transform(origin+Point(Get(e,"Rect")),Main.UIScaleMatrix);
            }
            Vector2 Cell(int i) => Vector2.Transform(Point(Get(((IList)Get(popup,"cells"))[i],"Rect")),Main.UIScaleMatrix);
            void WaitFor(long command)
            {
                NativeQuickItemChecks.Until(()=>{UiFrame(context,Vector2.Zero,false);return settings.Ready;});
                Require(settings.CompletionSucceeded && settings.CompletedCommandId==command,"exact observation preference completion " + command);
            }
            void Hint(object e,string expected)
            {
                UiFrame(context,Position(e),false);
                graphics.Pixels(()=>Call(shell,"DrawLayer"),Main.UIScaleMatrix,Main.screenWidth,Main.screenHeight);
                var hint=Get(Get(shell,"renderer"),"HintLayout");
                Require((bool)Get(hint,"Visible") && string.Concat(((IEnumerable)Get(hint,"Lines")).Cast<object>().Select(l=>(string)Get(l,"Text")))==expected,
                    "actual hover text: "+expected);
            }
            void Snapshot(string name,bool terrain,bool damage)
            {
                var matrix=Main.UIScaleMatrix;
                int w=Main.screenWidth,h=Main.screenHeight;
                Require((bool)Get(popup,"Visible"),"visible explosion popup for "+name);
                graphics.Image(Path.Combine(output,name+".png"),()=>Call(shell,"DrawLayer"),matrix,w,h);
                var pixels=graphics.Pixels(()=>Call(shell,"DrawLayer"),matrix,w,h);
                for(int i=0;i<2;i++)
                {
                    var rect=Get(((IList)Get(popup,"cells"))[i],"Rect");
                    int center=(int)(((float)Get(rect,"X")+(float)Get(rect,"Width")/2)*matrix.M11+matrix.M41);
                    int bottom=(int)((float)Get(rect,"Bottom")*matrix.M22+matrix.M42);
                    Color expected=(i==0?terrain:damage)?Color.LightGreen:Color.IndianRed;
                    int rows=0;
                    for(int y=bottom-12;y<bottom;y++)
                        if(pixels[y*w+center]==expected && pixels[y*w+center-4]==expected && pixels[y*w+center+4]==expected)rows++;
                    Require(rows==2,"two device rows in the current cell color: "+name+" cell="+i+" matrix="+matrix);
                }
                Console.WriteLine("EXPLOSION UI "+name+" matrix="+matrix);
            }
        }
    }
}
