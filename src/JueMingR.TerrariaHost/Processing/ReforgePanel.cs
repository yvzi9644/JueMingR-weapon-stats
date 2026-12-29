using System;
using System.Collections.Generic;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Processing
{
    // The misc page owns only the standard switch row and key slot. Its
    // height is independent of the selection in the goblin's inventory UI.
    internal sealed class ReforgePanel
    {
        internal sealed class Part {internal F5Element Element;internal int Command;internal bool Enabled,Selected;}
        private readonly HostProcessing host;
        private readonly F5Interaction shell;
        private readonly ItemsRenderer renderer=new ItemsRenderer();
        internal readonly List<Part> Parts=new List<Part>();
        private bool ready,previousLeft,leftTail,rightTail,available;
        private long revision=-1,session=-1;
        private int generation=-1;
        private float scroll;
        private F5Rect view;
        private Matrix matrix;
        private Vector2 pointer;
        private Part armed;
        internal Action<string,F5Rect> HotkeyClicked;
        internal bool OwnsPointer {get;private set;}
        internal bool ConsumeLeft {get;private set;}
        internal bool ConsumeRight {get;private set;}
        internal float Height {get;private set;}
        internal bool SecondaryOnly;
        internal ReforgePanel(HostProcessing host,F5Interaction shell)
        {
            this.host=host;this.shell=shell;
            var prior=shell.BeforeLeave;shell.BeforeLeave=p=>{if(prior!=null && !prior(p))return false;Suspend();return true;};
        }
        internal bool SecondaryEntryAt(Vector2 point)
        { return ready && shell.Visible && shell.Page==1 && generation==shell.Layout.Generation && scroll==shell.Scroll && view.Contains(point.X,point.Y) && Parts.Exists(p=>p.Enabled && p.Command==6 && p.Element.Rect.Contains(point.X,point.Y)); }
        internal void ProcessInput(bool active,Vector2 point,bool geometryCurrent,bool focused,bool blocked)
        {
            bool secondaryOnly=SecondaryOnly;SecondaryOnly=false;
            pointer=point;bool left=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,right=PlayerInput.MouseInfo.RightButton==ButtonState.Pressed;
            bool on=active && focused && shell.Visible && shell.Page==1 && session==host.Runtime.Generation;
            if(!on)Suspend();
            if(!geometryCurrent || generation!=shell.Layout.Generation || revision!=host.Settings[2].Revision || available!=host.Controls(2) || scroll!=shell.Scroll || view.X!=shell.X+shell.Layout.Viewport.X || view.Y!=shell.Y+shell.Layout.Viewport.Y)armed=null;
            OwnsPointer=ready && view.Contains(point.X,point.Y);
            if(OwnsPointer){if(left)leftTail=true;if(right)rightTail=true;}
            Part hit=null;
            if(OwnsPointer && !blocked && geometryCurrent)
                foreach(var part in Parts)if(part.Command!=0 && (!secondaryOnly || part.Command==6) && part.Enabled && part.Element.Rect.Contains(point.X,point.Y)){hit=part;break;}
            if(blocked)armed=null;
            if(left && !previousLeft)armed=hit;
            if(!left && previousLeft && armed!=null && ReferenceEquals(armed,hit))
            {
                if(hit.Command==6)HotkeyClicked?.Invoke(HostProcessing.Actions[2],hit.Element.Rect);
                else host.Set(2,hit.Command==4);
            }
            ConsumeLeft=leftTail;ConsumeRight=rightTail;
            if(focused && !left){leftTail=false;armed=null;}
            if(focused && !right)rightTail=false;
            previousLeft=!focused || left;
        }
        internal void Prepare(bool active,Matrix transform,float contentStart)
        {
            if(!active || !shell.Visible || shell.Page!=1 || !renderer.Refresh()){Suspend();return;}
            PrepareLayout(transform,contentStart);
        }
        internal void PrepareLayout(Matrix transform,float contentStart)
        {
            matrix=transform;var next=shell.Layout.Viewport.Offset(shell.X,shell.Y);
            var settings=host.Settings[2];
            if(ready && generation==shell.Layout.Generation && revision==settings.Revision && available==host.Controls(2) && session==host.Runtime.Generation && scroll==shell.Scroll && view.X==next.X && view.Y==next.Y)return;
            view=next;ready=true;armed=null;Parts.Clear();scroll=shell.Scroll;
            revision=settings.Revision;available=host.Controls(2);session=host.Runtime.Generation;generation=shell.Layout.Generation;
            float y=contentStart;var rows=new List<F5Element>();
            new F5RowLayout(rows,shell.Layout.TextSize).Row(ref y,0,view.Width,HostProcessing.Names[2],new[]{"开启","关闭","键"},description:new F5RowDescription(HostProcessing.Actions[2],HostProcessing.Help[2]));
            Height=y;
            foreach(var e in rows)
            {
                if(e.Rect.Bottom<=scroll || e.Rect.Y>=scroll+view.Height)continue;
                int command=e.Kind==F5ElementKind.Hotkey?6:e.Kind==F5ElementKind.Button?e.Text=="开启"?4:5:0;
                var element=new F5Element(e.Kind,e.Rect.Offset(view.X,view.Y-scroll),e.Text,e.TextSize,e.TextScale,e.Command,command==6?HostProcessing.Actions[2]:null,e.Description,e.HintRect.Offset(view.X,view.Y-scroll));
                Parts.Add(new Part{Element=element,Command=command,Enabled=available,Selected=(command==4 || command==5) && settings.Value.Enabled==(command==4)});
            }
        }
        internal string Hint(float x,float y,out F5Rect target,F5Rect? clip=null)
        {
            target=default(F5Rect);var visible=clip.HasValue?F5HintLayout.Intersect(view,clip.Value):view;
            if(!ready || !visible.Contains(x,y))return null;
            foreach(var p in Parts)
            {
                var rect=p.Element.Description!=null?p.Element.HintRect:p.Element.Rect;if(!rect.Contains(x,y))continue;
                target=F5HintLayout.Intersect(rect,visible);
                if(p.Command==6)return F5HotkeyHints.Toggle;
                if(p.Element.Description!=null)return host.Error??host.Settings[2].Message??HostProcessing.Help[2];
            }
            return null;
        }
        internal void Draw(Action<F5Rect> keyboard)
        {
            if(!ready)return;
            renderer.Pass(matrix,view,()=>
            {
                foreach(var p in Parts)
                {
                    var e=p.Element;
                    if(p.Command==6)keyboard?.Invoke(e.Rect);
                    else if(e.Kind==F5ElementKind.Panel)renderer.Panel(e.Rect);
                    else if(e.Kind!=F5ElementKind.Button)renderer.Label(e);
                    else renderer.Button(e,p.Selected,p.Enabled,p.Command==5,e.Rect.Contains(pointer.X,pointer.Y));
                }
            });
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = false;
        }
        internal void Suspend(){if(!ready)return;ready=false;armed=null;OwnsPointer=false;Parts.Clear();renderer.Dispose();}
    }
}
