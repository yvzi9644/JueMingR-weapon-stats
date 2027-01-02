using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Recovery
{
    internal sealed class PotionConfigurationPopup
    {
        // Separate overlay ownership: keep the complete physical gesture after
        // closing, and reject releases prepared for another layout or setting.
        private readonly HostRecovery host;
        private readonly Func<string,float,F5Size> measure;
        private const string Explanation="绿线允许使用，红线禁止使用";
        private string Title {get{return feature==0?"自动回血 · 配置":"自动回蓝 · 配置";}}
        private readonly ItemsRenderer renderer=new ItemsRenderer();
        private readonly List<F5Rect> cells=new List<F5Rect>();
        private readonly Dictionary<int,Texture2D> icons=new Dictionary<int,Texture2D>();
        private F5Rect body,close,anchor,title,explanation;
        private Matrix matrix;
        private Vector2 screen,pointer;
        private int feature=-1,armed=-1,rows,columns,firstRow,skin,visibleStart=-1;
        private bool iconsPrepared;
#if DEBUG
        internal int LayoutBuilds {get;private set;}
#endif
        private long revision,session;
        private bool previousLeft,leftTail,rightTail,previousEscape;
        internal bool Visible {get{return feature>=0;}}
        internal int Feature {get{return feature;}}
        internal int[] Candidates {get;private set;}=new int[0];
        internal F5Rect Panel {get;private set;}
        internal bool OwnsPointer {get;private set;}
        internal bool ConsumeLeft {get;private set;}
        internal bool ConsumeRight {get;private set;}
        internal bool ConsumeWheel {get;private set;}
        internal Action Opened;
        internal PotionConfigurationPopup(HostRecovery host,Func<string,float,F5Size> measure){this.host=host;this.measure=measure;}
        internal void Open(int target,F5Rect button)
        {
            bool same=Visible && feature==target;Close();if(same)return;
            feature=target;anchor=button;Candidates=host.Catalog.Get(target==0);firstRow=0;session=host.Runtime.Generation;Opened?.Invoke();
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = ConsumeWheel = false;
        }
        internal void Close(){feature=-1;armed=-1;visibleStart=-1;iconsPrepared=false;cells.Clear();icons.Clear();renderer.Dispose();}
        internal bool Contains(float x,float y){return Visible && Panel.Contains(x,y);}
        internal bool Captured {get{return armed!=-1 || leftTail || rightTail;}}
        internal void Prepare(Matrix transform,Vector2 physical,F5Rect button,bool resources)
        {
            if(!Visible)return;
            if(resources && !renderer.Refresh())return;
            // A permission change invalidates an old press but never moves a
            // cell. Wheel input is projected on Prepare, together with icons.
            if(revision!=host.Potions.Revision){revision=host.Potions.Revision;armed=-1;}
            if(visibleStart==firstRow*columns && screen==physical && matrix==transform &&
                F5PopupPlacement.SameAnchor(anchor,button) && skin==renderer.Generation && (!resources || iconsPrepared))return;
            armed=-1;
            var titleSize=measure(Title,.7f);var explanationSize=measure(Explanation,.6f);
            float requiredWidth=titleSize.Width+explanationSize.Width+74,header=Math.Max(44,Math.Max(titleSize.Height,explanationSize.Height)+16);
            Vector2 logical=physical/transform.M11;float width=Math.Min(Math.Max(352,requiredWidth),logical.X-24),maxHeight=Math.Min(400,logical.Y-24);
            if(width<requiredWidth || maxHeight<header+8+ItemsLayout.CandidateSize+ItemsLayout.Gap){Close();return;}
            int cols=ItemsLayout.Columns(width,ItemsLayout.CandidateWidth),visibleRows=Math.Max(1,(int)((maxHeight-header-8)/(ItemsLayout.CandidateSize+ItemsLayout.Gap)));
            int totalRows=(Candidates.Length+cols-1)/cols;visibleRows=Math.Min(visibleRows,Math.Max(1,totalRows));
            firstRow=Math.Min(firstRow,Math.Max(0,totalRows-visibleRows));
            float height=header+8+visibleRows*(ItemsLayout.CandidateSize+ItemsLayout.Gap),x=button.Right+8;
            if(x+width>logical.X-12)x=button.X-width-8;
            x=Math.Max(12,Math.Min(logical.X-width-12,x));float y=Math.Max(12,Math.Min(logical.Y-height-12,button.Y));
            x=(float)Math.Floor(x);y=(float)Math.Floor(y);
            Panel=new F5Rect(x,y,width,height);screen=physical;matrix=transform;anchor=button;skin=renderer.Generation;rows=visibleRows;columns=cols;
            body=new F5Rect(x+4,y+header,width-8,height-header-4);close=new F5Rect(Panel.Right-40,y+(header-32)/2,32,32);
            title=new F5Rect(x+8,y+4,titleSize.Width+4,header-8);explanation=new F5Rect(title.Right+12,y+4,explanationSize.Width+4,header-8);cells.Clear();
            for(int i=firstRow*cols;i<Candidates.Length && i<(firstRow+visibleRows)*cols;i++)
            {
                cells.Add(new F5Rect(x+8+(i%cols)*(ItemsLayout.CandidateWidth+ItemsLayout.Gap),body.Y+(i/cols-firstRow)*(ItemsLayout.CandidateSize+ItemsLayout.Gap),ItemsLayout.CandidateWidth,ItemsLayout.CandidateSize));
                int type=Candidates[i];if(resources && !icons.ContainsKey(type)){Main.instance.LoadItem(type);icons[type]=TextureAssets.Item[type]?.Value;}
            }
            visibleStart=firstRow*cols;iconsPrepared=resources;
#if DEBUG
            LayoutBuilds++;
#endif
        }
        internal void Process(bool active,KeyboardState keys,Vector2 point,Matrix transform,Vector2 physical,bool focused,int wheel)
        {
            pointer=point;OwnsPointer=ConsumeWheel=false;ConsumeLeft=leftTail;ConsumeRight=rightTail;
            bool left=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,right=PlayerInput.MouseInfo.RightButton==ButtonState.Pressed,escape=keys.IsKeyDown(Keys.Escape);
            if(!active || !focused || session!=host.Runtime.Generation){Close();previousLeft=focused?left:true;previousEscape=focused?escape:true;if(focused){if(!left)leftTail=false;if(!right)rightTail=false;}return;}
            if(!Visible){previousLeft=left;previousEscape=escape;if(!left)leftTail=false;if(!right)rightTail=false;return;}
            bool current=visibleStart==firstRow*columns && matrix==transform && screen==physical && revision==host.Potions.Revision;
            if(icons.Count>0 && (!renderer.Refresh() || renderer.Generation!=skin))current=false;
            OwnsPointer=Captured || Contains(point.X,point.Y);
            if(escape && !previousEscape){host.Input.ConsumeCancellation((int)Keys.Escape);Close();}
            previousEscape=escape;
            int hit=-1;if(current){if(close.Contains(point.X,point.Y))hit=-2;else for(int i=0;i<cells.Count;i++)if(cells[i].Contains(point.X,point.Y)){hit=visibleStart+i;break;}}
            if(left && !previousLeft)armed=hit;
            if(!current)armed=-1;
            if(OwnsPointer){if(left)leftTail=true;if(right)rightTail=true;for(int key=256;key<=260;key++)if(host.Input.Hotkeys.IsNew(key))host.Input.Hotkeys.SuppressKey(key);}
            if(Visible && !left && previousLeft && armed==hit && hit!=-1)
            {
                if(hit==-2)Close();
                else if(host.Controls(feature))
                {
                    // ChangeType adds to the exclusion list when currently allowed.
                    int type=Candidates[hit];host.Potions.Set(host.Potions.Value.ChangeType(feature,type,Allowed(type)));
                }
            }
            if(Visible && visibleStart>=0 && Contains(point.X,point.Y) && wheel!=0){firstRow=Math.Max(0,Math.Min(Math.Max(0,(Candidates.Length+columns-1)/columns-rows),firstRow+(wheel<0?1:-1)));armed=-1;ConsumeWheel=true;}
            ConsumeLeft=leftTail;ConsumeRight=rightTail;if(!left){leftTail=false;armed=-1;}if(!right)rightTail=false;previousLeft=left;
        }
        internal string Hint(float x,float y,out F5Rect rect)
        {rect=default(F5Rect);if(!Visible)return null;for(int i=0;i<cells.Count;i++)if(cells[i].Contains(x,y)){rect=cells[i];return host.Catalog.Describe(Candidates[visibleStart+i],feature);}return null;}
        private bool Allowed(int type) => feature==0?host.Potions.Value.LifeAllowed(type):host.Potions.Value.ManaAllowed(type);
        internal void Draw()
        {
            if(!Visible)return;
            renderer.Pass(matrix,Panel,()=>
            {
                renderer.Panel(Panel);renderer.Text(Title,title,Color.White,.7f);renderer.Text(Explanation,explanation,Color.White,.6f);
                renderer.CloseButton(close,close.Contains(pointer.X,pointer.Y),armed==-2);
            });
            renderer.Pass(matrix,body,()=>
            {
                bool enabled=host.Controls(feature);
                for(int i=0;i<cells.Count;i++)
                {
                    int type=Candidates[visibleStart+i];var rect=cells[i];
                    renderer.ItemButton(rect,enabled,rect.Contains(pointer.X,pointer.Y));
                    Texture2D icon;
                    if(icons.TryGetValue(type,out icon))renderer.PreparedItem(type,icon,ItemsLayout.IconBounds(rect,true));
                    // Show permission even without stock or during a save.
                    renderer.ItemUnderline(rect,Allowed(type));
                }
            });
        }
    }
}
