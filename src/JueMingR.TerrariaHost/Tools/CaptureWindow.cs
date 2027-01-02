using System;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Tools
{
    internal sealed class CaptureWindow
    {
        internal static readonly string[] Names={"鱼饵","仙灵","金色","宝石","普通","松露虫","七彩草蛉","其他"};
        // One popup owns the pointer tail for both pages. Only the selected
        // page's owner may read or submit settings, including after reflow.
        private static readonly string[] Materials={"泥沙块","雪泥块","沙漠化石","钓鱼垃圾","发光苔藓","臭臭","蜂巢","贝壳堆","黑曜石"};
        internal HostTools Tools;
        internal Processing.HostProcessing Processing;
        internal bool Extraction {get;private set;}
        private string[] Labels => Extraction?Materials:Names;
        private string Caption => Extraction?"自动提炼配置":"自动捕捉配置";
        private long Session => Extraction?Processing.Runtime.Generation:Tools.Runtime.Generation;
        private Input.HostInputState InputState => Extraction?Processing.Input:Tools.Input;
        private long Revision => Extraction?Processing.Settings[1].Revision:Tools.Settings[0].Revision;
        private bool Enabled => Extraction?Processing.Controls(1):Tools.Controls(0);
        private int Mask => Extraction?Processing.Settings[1].Value.Materials:Tools.Settings[0].Value.Categories;
        private void Toggle(int hit)
        {
            int mask=Mask^(1<<hit);
            if(Extraction)
            {
                var settings=Processing.Settings[1];
                settings.Set(new Features.Processing.ProcessingOptions(settings.Value.Enabled,materials:mask));
            }
            else Tools.Settings[0].Set(Tools.Settings[0].Value.WithCategories(mask));
        }
        private readonly Func<string,float,F5Size> measure;
        private readonly ItemsRenderer renderer=new ItemsRenderer();
        private F5Rect[] cells;
        private F5Element[] buttons;
        internal int LayoutBuilds {get;private set;}
        private F5Rect anchor,close,title;
        private Matrix matrix;
        private int layoutGeneration=-1;
        private Vector2 screen,pointer;
        private long revision,session;
        private int armed=-1,skin;
        private bool previousLeft,previousEscape,leftTail,rightTail,layoutDirty=true;
        internal bool Visible {get;private set;}
        internal bool Captured {get{return armed!=-1 || leftTail || rightTail;}}
        internal F5Rect Panel {get;private set;}
        internal bool OwnsPointer {get;private set;}
        internal bool ConsumeLeft {get;private set;}
        internal bool ConsumeRight {get;private set;}
        internal bool CanHint {get;private set;}
        internal Action Opened;
        internal CaptureWindow(Func<string,float,F5Size> measure){this.measure=measure;}
        internal void Open(F5Rect button){Show(button,false);}
        internal void OpenExtraction(F5Rect button){Show(button,true);}
        private void Show(F5Rect button,bool extraction)
        {
            bool same=Visible && Extraction==extraction;
            Close();if(same)return;
            Extraction=extraction;
            if(cells==null || cells.Length!=Labels.Length){cells=new F5Rect[Labels.Length];buttons=new F5Element[Labels.Length];}
            Visible=true;layoutDirty=true;anchor=button;session=Session;Opened?.Invoke();
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = false;
        }
        internal void Close(){Visible=false;armed=-1;CanHint=false;renderer.Dispose();}
        internal bool Contains(float x,float y){return Visible && Panel.Contains(x,y);}
        internal void MoveAnchor(F5Rect current,int generation)
        {
            // The entry can move after an upstream list or font changes. Keep
            // this same window, but never commit a press using its old cells.
            if(anchor.X==current.X && anchor.Y==current.Y && anchor.Width==current.Width && anchor.Height==current.Height && layoutGeneration==generation)return;
            anchor=current;layoutGeneration=generation;layoutDirty=true;armed=-1;
        }
        internal void Prepare(Matrix transform,Vector2 physical,bool resources=true)
        {
            if(!Visible)return;if(resources && !renderer.Refresh())return;
            if(revision!=Revision){armed=-1;revision=Revision;}
            if(!layoutDirty && buttons[0]!=null && screen==physical && matrix==transform && skin==renderer.Generation)return;
            float longest=0,tallest=0;
            for(int i=0;i<Labels.Length;i++){var size=measure(Labels[i],.7f);longest=Math.Max(longest,size.Width);tallest=Math.Max(tallest,size.Height);}
            // Keep the two-column hit targets. Below the label allow for the
            // two physical underline rows and rounding even at half scale.
            var caption=measure(Caption,.75f);
            float cellWidth=Math.Max(30,longest+36),row=Math.Max(34,tallest+14),header=Math.Max(40,caption.Height+12);
            float width=Math.Max(cellWidth*2+24,caption.Width+58);
            float height=header+row*((Labels.Length+1)/2)+8;Vector2 logical=physical/transform.M11;
            if(width>logical.X-24 || height>logical.Y-24){Close();return;}
            float x=Math.Max(12,Math.Min(logical.X-width-12,anchor.Right+8)),y=Math.Max(12,Math.Min(logical.Y-height-12,anchor.Y));
            var panel=new F5Rect(x,y,width,height);
            if(screen!=physical || matrix!=transform || Panel.X!=x || Panel.Y!=y || Panel.Width!=width || Panel.Height!=height || revision!=Revision || skin!=renderer.Generation)armed=-1;
            Panel=panel;screen=physical;matrix=transform;revision=Revision;skin=renderer.Generation;
            close=new F5Rect(panel.Right-38,y+(header-32)/2,32,32);
            title=new F5Rect(x+8,y+4,close.X-x-14,header-8);
            float gridX=x+(width-(cellWidth*2+8))/2;
            for(int i=0;i<Labels.Length;i++){cells[i]=new F5Rect(gridX+i%2*(cellWidth+8),y+header+i/2*row,cellWidth,row-4);buttons[i]=new F5Element(F5ElementKind.Button,cells[i],Labels[i],measure(Labels[i],.7f),.7f,F5Command.None);}LayoutBuilds++;
            layoutDirty=false;
        }
        internal void Process(bool active,KeyboardState keys,Vector2 point,Matrix transform,Vector2 physical,bool focused)
        {
            pointer=point;OwnsPointer=false;CanHint=false;ConsumeLeft=leftTail;ConsumeRight=rightTail;
            bool left=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,right=PlayerInput.MouseInfo.RightButton==ButtonState.Pressed,escape=keys.IsKeyDown(Keys.Escape);
            if(!active || !focused || Visible && session!=Session){Close();previousLeft=focused?left:true;previousEscape=focused?escape:true;if(focused){if(!left)leftTail=false;if(!right)rightTail=false;}return;}
            if(!Visible){previousLeft=left;previousEscape=escape;if(!left)leftTail=false;if(!right)rightTail=false;return;}
            bool current=matrix==transform && screen==physical && revision==Revision && renderer.Refresh() && skin==renderer.Generation;
            OwnsPointer=Captured || Contains(point.X,point.Y);int hit=-1;
            if(current){if(close.Contains(point.X,point.Y))hit=-2;else for(int i=0;i<Labels.Length;i++)if(cells[i].Contains(point.X,point.Y)){hit=i;break;}}
            if(escape && !previousEscape){InputState.ConsumeCancellation((int)Keys.Escape);Close();}previousEscape=escape;
            if(left && !previousLeft)armed=hit;if(!current)armed=-1;
            if(OwnsPointer){if(left)leftTail=true;if(right)rightTail=true;for(int key=256;key<=260;key++)if(InputState.Hotkeys.IsNew(key))InputState.Hotkeys.SuppressKey(key);}
            if(Visible && !left && previousLeft && armed==hit && hit!=-1){if(hit==-2)Close();else if(Enabled)Toggle(hit);}
            ConsumeLeft=leftTail;ConsumeRight=rightTail;if(!left){leftTail=false;armed=-1;}if(!right)rightTail=false;previousLeft=left;
            CanHint=Visible && current && !left && !right && !ConsumeLeft && !ConsumeRight;
        }
        internal string Hint(float x,float y,out F5Rect rect)
        {
            rect=default(F5Rect);if(!Visible)return null;
            for(int i=0;i<Labels.Length;i++)
            {
                if(!cells[i].Contains(x,y))continue;
                rect=cells[i];
                // Operational feedback may describe a previous bag, reforge
                // or mining attempt. Only an unavailable owner or this
                // setting's own warning may replace the category explanation.
                if(Extraction)return (!Processing.Available?Processing.Error:null)??Processing.Settings[1].Message??(
                    i==3?"开启后允许自动提炼旧鞋、海草、锡罐":
                    i==4?"开启后允许自动提炼熔岩苔藓、氩苔藓、氪苔藓、氙苔藓、氖苔藓、氦苔藓":"开启后允许自动提炼"+Labels[i]);
                return (!Tools.Available?Tools.Error:null)??Tools.Settings[0].Message??(i==7?"保留此分类，当前原版没有单独归入此类的捕捉目标。":"开启后允许主动捕捉"+Names[i]);
            }
            return null;
        }
        internal void Draw()
        {
            if(!Visible)return;
            renderer.Pass(matrix,Panel,()=>
            {
                renderer.Panel(Panel);renderer.Text(Caption,title,Color.White,.75f);
                renderer.CloseButton(close,close.Contains(pointer.X,pointer.Y),armed==-2);
                // Saving can block clicks without changing the committed mask.
                int mask=Mask;bool enabled=Enabled;
                for(int i=0;i<Labels.Length;i++)
                    renderer.Button(buttons[i],true,enabled,(mask&(1<<i))==0,cells[i].Contains(pointer.X,pointer.Y),armed==i);
            });
        }
    }
}
