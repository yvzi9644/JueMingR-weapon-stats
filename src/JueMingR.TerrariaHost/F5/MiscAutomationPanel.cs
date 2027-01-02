using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.F5
{
    // Miscellaneous presentation blocks share final geometry here. Settings,
    // hotkey identities and automation remain with their business owners.
    internal sealed class MiscAutomationPanel
    {
        private readonly F5Interaction shell;
        private readonly ItemsRenderer renderer=new ItemsRenderer();
        private readonly List<ItemUiControl> controls=new List<ItemUiControl>();
        private readonly List<F5Element> elements=new List<F5Element>();
        internal Tools.ToolsPanel ToolsPanel {get;private set;}
        internal CoinDeposit.CoinPanel CoinPanel {get;private set;}
        internal AfkModeRow AfkRow {get;private set;}
        internal Instruments.HostInstrumentGuide Guide {get;private set;}
        private static readonly F5RowDescription guideDescription=new F5RowDescription(Instruments.HostInstrumentGuide.ActionId,
            "手持乐器时显示音区和鼠标所在的音调、和弦或鼓声");
        private readonly List<F5Element> guideRows=new List<F5Element>();
        private ItemUiControl guideOn,guideOff;
        private Instruments.HostInstrumentLibrary library;
        private Func<bool> openLibrary;
        private readonly List<F5Element> libraryRows=new List<F5Element>();
        private ItemUiControl libraryControl;
        private static readonly F5RowDescription libraryDescription=new F5RowDescription(Instruments.HostInstrumentLibrary.ActionId,
            "导入本地 TXT 数字谱，选曲后用乐器自动演奏");
        internal Action<string,F5Rect> HotkeyClicked;
        private Action<F5Rect> companionOpen;
        private static readonly F5RowDescription companionDescription=new F5RowDescription("companions.manage","创建和管理自己的队友，查看背包、装备与行为设置");
        private readonly List<F5Element> companionRows=new List<F5Element>();
        private ItemUiControl companionControl;
        internal F5Rect CompanionAnchor {get{return companionControl?.Rect??default(F5Rect);}}
        private F5Rect view;
        private Matrix matrix;
        private Vector2 pointer;
        private float start=-1,scroll;
        private int generation=-1,skin=-1;
        private bool ready,dirty=true,previousLeft,leftTail,rightTail;
        private ItemUiControl armed;
        internal float Height {get;private set;}
        internal int LayoutBuildCount {get;private set;}
        internal F5Rect ConfigurationAnchor {get{return ToolsPanel==null?default(F5Rect):ToolsPanel.ConfigurationAnchor(view,scroll);}}
        internal bool OwnsPointer {get;private set;}
        internal bool ConsumeLeft {get;private set;}
        internal bool ConsumeRight {get;private set;}
        internal bool OwnsTextToken {get{return AfkRow?.OwnsTextToken==true;}}
        internal bool NeedsBuild {get{return dirty || ToolsPanel!=null && ToolsPanel.NeedsBuild || CoinPanel!=null && CoinPanel.NeedsBuild || AfkRow?.NeedsBuild==true;}}
        internal MiscAutomationPanel(F5Interaction shell){this.shell=shell;}
        internal void AttachCompanions(Action<F5Rect> open){companionOpen=open;dirty=true;}
        internal void AttachTools(Tools.HostTools host,Action<F5Rect> configure){ToolsPanel=new Tools.ToolsPanel(host){Configure=configure};dirty=true;}
        internal void AttachCoins(CoinDeposit.HostCoinDeposit host){CoinPanel=new CoinDeposit.CoinPanel(host);dirty=true;}
        internal void AttachAfk(AfkMode.HostAfkMode host){AfkRow=new AfkModeRow(host,shell);dirty=true;}
        internal void AttachInstrumentGuide(Instruments.HostInstrumentGuide guide){Guide=guide;dirty=true;}
        internal void AttachInstrumentLibrary(Instruments.HostInstrumentLibrary owner,Func<bool> open)
        {library=owner;openLibrary=open;dirty=true;}
        internal void BeforeInput(bool active){AfkRow?.TextInput.BeforeSample(active && shell.Visible && shell.Page==1);}
        internal void Prepare(bool active,Matrix transform,float bottom)
        {
            if(!active || !shell.Visible || shell.Page!=1){Suspend();return;}
            if(!renderer.Refresh()){ready=false;return;}
            PrepareLayout(transform,bottom);
        }
        internal void PrepareLayout(Matrix transform,float bottom)
        {
            var next=shell.Layout.Viewport.Offset(shell.X,shell.Y);
            bool build=NeedsBuild || start!=bottom || generation!=shell.Layout.Generation || skin!=renderer.Generation || view.Width!=next.Width;
            bool project=build || scroll!=shell.Scroll || view.X!=next.X || view.Y!=next.Y || matrix!=transform || !ready;
            matrix=transform;view=next;ready=true;
            if(build)
            {
                ToolsPanel?.Build(bottom,view.Width,shell.Layout.TextSize);
                float y=ToolsPanel==null?bottom:ToolsPanel.Height;
                CoinPanel?.Build(y,view.Width,shell.Layout.TextSize);
                y=CoinPanel==null?y:CoinPanel.Height;
                AfkRow?.Build(y,view.Width,shell.Layout.TextSize);
                y=AfkRow==null?y:AfkRow.Height;guideRows.Clear();
                if(Guide!=null)new F5RowLayout(guideRows,shell.Layout.TextSize).Row(ref y,0,view.Width,
                    Instruments.HostInstrumentGuide.Name,new[]{"开启","关闭","键"},description:guideDescription);
                libraryRows.Clear();
                if(library!=null)new F5RowLayout(libraryRows,shell.Layout.TextSize).Row(ref y,0,view.Width,
                    "自动演奏",new[]{"打开曲库","键"},description:libraryDescription);
                companionRows.Clear();
                if(companionOpen!=null)new F5RowLayout(companionRows,shell.Layout.TextSize).Row(ref y,0,view.Width,"AI 队友",new[]{"管理","键"},description:companionDescription);
                Height=y;dirty=false;LayoutBuildCount++;
            }
            if(project)
            {
                armed=null;controls.Clear();elements.Clear();
                ToolsPanel?.Project(view,shell.Scroll,controls,elements);
                CoinPanel?.Project(view,shell.Scroll,controls,elements);
                AfkRow?.Project(view,shell.Scroll,controls,elements);
                ProjectGuide();
                libraryControl=ProjectEntry(libraryRows,Instruments.HostInstrumentLibrary.ActionId);
                companionControl=ProjectEntry(companionRows,CompanionWindow.ActionId);
            }
            if(libraryControl!=null)libraryControl.Enabled=library.Available;
            // The hotkey changes only the switch. Keep the existing layout
            // and unrelated pointer captures when the preference changes.
            if(guideOn!=null && guideOff!=null)
            {
                guideOn.Enabled=guideOff.Enabled=Guide.ControlsEnabled;
                guideOn.Selected=Guide.DisplayEnabled;guideOff.Selected=!guideOn.Selected;
            }
            AfkRow?.PrepareEdit(shell.Layout.DynamicTextSize);
            start=bottom;scroll=shell.Scroll;generation=shell.Layout.Generation;skin=renderer.Generation;
        }
        private ItemUiControl ProjectEntry(List<F5Element> rows,string action)
        {
            ItemUiControl button=null;
            foreach(var e in rows)
            {
                var rect=e.Rect.Offset(view.X,view.Y-shell.Scroll);
                var projected=new F5Element(e.Kind,rect,e.Text,e.TextSize,e.TextScale,e.Command,
                    e.Kind==F5ElementKind.Hotkey?action:e.HotkeyTarget,e.Description,e.HintRect.Offset(view.X,view.Y-shell.Scroll));
                if(e.Kind==F5ElementKind.Button){button=new ItemUiControl{Rect=rect,Element=projected,Enabled=true};controls.Add(button);}
                else if(e.Kind==F5ElementKind.Hotkey)controls.Add(new ItemUiControl{Command=ItemUiCommand.Hotkey,Rect=rect,Element=projected,Enabled=true});
                else elements.Add(projected);
            }
            return button;
        }
        private void ProjectGuide()
        {
            guideOn=guideOff=null;
            foreach(var e in guideRows)
            {
                var rect=e.Rect.Offset(view.X,view.Y-shell.Scroll);
                bool key=e.Kind==F5ElementKind.Hotkey;
                var projected=new F5Element(e.Kind,rect,e.Text,e.TextSize,e.TextScale,e.Command,
                    key?Instruments.HostInstrumentGuide.ActionId:e.HotkeyTarget,e.Description,e.HintRect.Offset(view.X,view.Y-shell.Scroll));
                if(!key && e.Kind!=F5ElementKind.Button){elements.Add(projected);continue;}
                var control=new ItemUiControl{Rect=rect,Element=projected,Enabled=true};
                if(key)control.Command=ItemUiCommand.Hotkey;
                else if(e.Text=="开启"){control.Command=ItemUiCommand.Enable;guideOn=control;}
                else {control.Command=ItemUiCommand.Disable;guideOff=control;}
                controls.Add(control);
            }
        }
        internal bool SecondaryOnly;
        internal bool SecondaryEntryAt(Vector2 point)
        { return ready && shell.Visible && shell.Page==1 && generation==shell.Layout.Generation && scroll==shell.Scroll && view.Contains(point.X,point.Y) && controls.Exists(c=>c.Enabled && (ReferenceEquals(c,companionControl) || c.Command==ItemUiCommand.Hotkey || c.Command==ItemUiCommand.Tools && c.Argument==3) && c.Rect.Contains(point.X,point.Y)); }
        internal void ProcessInput(bool active,KeyboardState keys,Vector2 point,bool geometryCurrent,bool focused,bool blocked)
        {
            bool secondaryOnly=SecondaryOnly;SecondaryOnly=false;
            pointer=point;
            bool left=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,right=PlayerInput.MouseInfo.RightButton==ButtonState.Pressed;
            AfkRow?.TextInput.AfterSample(active && focused && shell.Visible && shell.Page==1 && !blocked,null,keys,focused);
            if(blocked)AfkRow?.Suspend();
            ConsumeLeft=leftTail;ConsumeRight=rightTail;OwnsPointer=false;
            if(!active || !focused || !shell.Visible || shell.Page!=1)
            {Suspend();previousLeft=focused?left:true;if(focused){if(!left)leftTail=false;if(!right)rightTail=false;}return;}
            bool current=ready && geometryCurrent && !blocked && !NeedsBuild && generation==shell.Layout.Generation && scroll==shell.Scroll &&
                view.X==shell.X+shell.Layout.Viewport.X && view.Y==shell.Y+shell.Layout.Viewport.Y;
            ItemUiControl hit=null;
            if(current && view.Contains(point.X,point.Y))foreach(var c in controls)if(c.Enabled && c.Rect.Contains(point.X,point.Y)){hit=c;break;}
            OwnsPointer=hit!=null || leftTail || rightTail;
            if(OwnsPointer){if(left)leftTail=true;if(right)rightTail=true;}
            if(secondaryOnly && hit!=null && !(ReferenceEquals(hit,companionControl) || hit.Command==ItemUiCommand.Hotkey || hit.Command==ItemUiCommand.Tools && hit.Argument==3))hit=null;
            if(left && !previousLeft){armed=hit;AfkRow?.PointerPressed(hit);}
            if(!current)armed=null;
            if(!left && previousLeft && armed!=null && ReferenceEquals(hit,armed))
            {
                if(ReferenceEquals(hit,libraryControl))openLibrary?.Invoke();
                else if(ReferenceEquals(hit,companionControl))companionOpen?.Invoke(hit.Rect);
                else if(ReferenceEquals(hit,guideOn) || ReferenceEquals(hit,guideOff))Guide.SetEnabled(ReferenceEquals(hit,guideOn));
                else if(hit.Command==ItemUiCommand.Hotkey)HotkeyClicked?.Invoke(hit.Element.HotkeyTarget,hit.Rect);
                else if(hit.Command==ItemUiCommand.Afk || hit.Command==ItemUiCommand.AfkGap)AfkRow?.Click(hit,matrix,generation,skin);
                else {if(hit.Command==ItemUiCommand.Tools)ToolsPanel?.Execute(hit);else if(hit.Command==ItemUiCommand.Coin)CoinPanel?.Execute(hit);dirty=true;}
            }
            ConsumeLeft=leftTail;ConsumeRight=rightTail;if(!left){leftTail=false;armed=null;}if(!right)rightTail=false;previousLeft=left;
        }
        internal void Draw(Action<F5Rect> keyboard,bool allowHints=true)
        {
            if(!ready || !shell.Visible || shell.Page!=1)return;
            renderer.Pass(matrix,view,()=>
            {
                foreach(var e in elements)if(e.Kind==F5ElementKind.Panel)renderer.Panel(e.Rect);else renderer.Label(e);
                foreach(var c in controls)if(c.Command==ItemUiCommand.Hotkey)keyboard?.Invoke(c.Rect);else if(c.Command==ItemUiCommand.AfkGap)AfkRow?.DrawField(renderer,c,allowHints && view.Contains(pointer.X,pointer.Y) && c.Rect.Contains(pointer.X,pointer.Y));else renderer.Button(c.Element,c.Selected,c.Enabled,c.Element.Text=="关闭",allowHints && view.Contains(pointer.X,pointer.Y) && c.Rect.Contains(pointer.X,pointer.Y));
            });
        }
        internal string Hint(float x,float y,out F5Rect rect,F5Rect? clip=null)
        {
            rect=default(F5Rect);
            if(!ready || NeedsBuild || generation!=shell.Layout.Generation || scroll!=shell.Scroll || !view.Contains(x,y) || clip.HasValue && !clip.Value.Contains(x,y))return null;
            foreach(var e in elements)if(ReferenceEquals(e.Description,companionDescription) && e.HintRect.Contains(x,y)){rect=e.HintRect;return companionDescription.Text;}
            foreach(var e in elements)if(ReferenceEquals(e.Description,guideDescription) && e.HintRect.Contains(x,y)){rect=e.HintRect;return Guide.StatusMessage??guideDescription.Text;}
            foreach(var e in elements)if(ReferenceEquals(e.Description,libraryDescription) && e.HintRect.Contains(x,y)){rect=e.HintRect;return libraryDescription.Text;}
            foreach(var c in controls)if(c.Command==ItemUiCommand.Hotkey && c.Rect.Contains(x,y)){rect=clip.HasValue?F5HintLayout.Intersect(c.Rect,clip.Value):c.Rect;
                if(c.Element.HotkeyTarget==Instruments.HostInstrumentLibrary.ActionId)return "双击设置打开曲库的快捷键";
                return c.Element.HotkeyTarget==CompanionWindow.ActionId?"双击设置打开或关闭 AI 队友管理窗的快捷键":c.Element.HotkeyTarget==Tools.HostTools.SelectAction?F5HotkeyHints.MiningSelection:F5HotkeyHints.Toggle;}
            string hint=ToolsPanel?.Hint(x,y,out rect);
            if(hint!=null)return hint;
            hint=CoinPanel?.Hint(x,y,out rect);
            return hint??AfkRow?.Hint(x,y,out rect);
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = false;
        }
        internal void Suspend(){AfkRow?.Suspend();armed=null;ready=false;OwnsPointer=false;renderer.Dispose();}
    }
}
