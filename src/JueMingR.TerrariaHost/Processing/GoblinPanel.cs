using System;
using System.Linq;
using JueMingR.Features.Processing;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Processing
{
    // The toggle and the visible rows use exactly the last painted UI units.
    // Capture survives hiding/collapsing the grid, including a drag to the
    // hammer. No gesture on this panel asks the native button to reforge.
    internal sealed class GoblinPanel
    {
        private static readonly GoblinPrefixGroup[] Groups=GoblinPrefixGroup.All;
        private const int Columns=3,CellWidth=56;
        private readonly HostProcessing host;
        private readonly ItemsRenderer renderer=new ItemsRenderer { ScaledTextOutline=true };
        private readonly UiTextMetrics metrics=new UiTextMetrics();
        private readonly F5HintLayout hint=new F5HintLayout();
        private readonly Func<string,float,F5Size> measureHint;
        private readonly Action paint;
        private readonly F5Element[] cells=new F5Element[Lang.prefix.Length];
        private readonly string[] labels=new string[Lang.prefix.Length],tips=new string[Lang.prefix.Length];
        private readonly F5Size[] sizes=new F5Size[Lang.prefix.Length];
        private readonly int[] visible=new int[Lang.prefix.Length];
        // One ordered slice per group, before folding and viewport clipping.
        // Only a different slot snapshot can change membership.
        private readonly int[] filtered=new int[Lang.prefix.Length],starts=new int[Groups.Length+1];
        private readonly bool[] expanded=new bool[Groups.Length];
        private readonly F5Rect[] headings=new F5Rect[Groups.Length],folds=new F5Rect[Groups.Length];
        private readonly string[] foldTips=new string[Groups.Length];
        private int count,top,maxTop,rows,rowHeight,armed=-1,hover=-1;
        private F5Element toggle;
        private F5Rect grid,bounds;
        private int resourceVersion;
        private Matrix matrix;
        private Vector2 screen;
        private ProcessingOptions selection;
        private ReforgeAvailability availability;
        private int skin=-1;
        private long session;
        private bool ready,showGrid,measured,dirty,leftWasDown,rightWasDown,leftTail,rightTail;
        internal bool OwnsPointer {get;private set;}
        internal bool ConsumeLeft {get;private set;}
        internal bool ConsumeRight {get;private set;}
        internal bool ConsumeWheel {get;private set;}
#if DEBUG
        internal int LayoutBuilds,CatalogBuilds;
#endif
        internal GoblinPanel(HostProcessing host){this.host=host;paint=Paint;measureHint=MeasureHint;}
        private bool Visible => Main.playerInventory && Main.InReforgeMenu && !Main.InGuideCraftMenu &&
            Main.npcShop==0 && host.Player!=null && host.Player.chest==-1 && host.Player.talkNPC>=0 && !Main.mapFullscreen && !Main.inFancyUI;
        private bool GeometryCurrent => ready && host.Runtime.Generation==session && Main.UIScaleMatrix==matrix &&
            screen==PlayerInput.OriginalScreenSize;
        private bool Current => GeometryCurrent && Visible && resourceVersion==host.Reforge.Targets.ResourceVersion && renderer.ResourcesCurrent;
        private bool InGrid(Vector2 point) => showGrid && grid.Contains(point.X,point.Y);
        internal bool Claims(Vector2 point) => Current && (toggle.Rect.Contains(point.X,point.Y) ||
            InGrid(point) && ReferenceEquals(availability,host.Reforge.Availability));

        internal void Process(bool active,Vector2 point,int wheel)
        {
            bool left=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed,right=PlayerInput.MouseInfo.RightButton==ButtonState.Pressed;
            hover=-1;ConsumeWheel=false;
            bool valid=active && Current && !PlayerInput.IgnoreMouseInterface;
            // Input can precede the next Draw. Retire stale targets immediately,
            // even on a same-type swap, without giving back a held press.
            bool sameSlot=valid && ReferenceEquals(availability,host.Reforge.Availability);
            bool inGrid=sameSlot && InGrid(point);
            bool over=inGrid || valid && toggle.Rect.Contains(point.X,point.Y);
            if(!sameSlot)armed=-1;
            if(inGrid && wheel!=0)
            {
                ConsumeWheel=true;armed=-1;
                int next=Math.Max(0,Math.Min(maxTop,top-Math.Sign(wheel)*Math.Max(1,Math.Abs(wheel/120))));
                if(next!=top){top=next;dirty=true;}
            }
            if(over)
            {
                if(!inGrid)hover=0;
                else if(!dirty)hover=Hit(point);
                if(left && !leftWasDown){leftTail=true;armed=CanClick(hover)?hover:-1;host.Input.ClaimUiMousePress(256);}
                if(right && !rightWasDown){rightTail=true;host.Input.ClaimUiMousePress(257);}
            }
            OwnsPointer=over || leftTail || rightTail;
            ConsumeLeft=leftTail;ConsumeRight=rightTail;
            if(!left)
            {
                if(armed>=0 && armed==hover && CanClick(armed))
                {
                    if(armed==0)host.Set(2,!host.Settings[2].Value.Enabled);
                    else if(armed<cells.Length)host.Reforge.Targets.Toggle(armed);
                    else
                    {
                        int group=armed-cells.Length;
                        expanded[group]=!expanded[group];
                        selection=null;
                        // Reveal the newly opened section, including its heading
                        // when there are more entries than the viewport can fit.
                        if(expanded[group])top=Math.Max(top,Math.Min(Start(group),Start(group+1)-rows));
                        dirty=true;
                    }
                }
                armed=-1;leftTail=false;
            }
            if(!right)rightTail=false;
            leftWasDown=left;rightWasDown=right;
        }
        private int Hit(Vector2 point)
        {
            for(int i=0;i<count;i++)
            {
                int id=visible[i];
                if(cells[id].Rect.Contains(point.X,point.Y))return id;
            }
            for(int i=0;i<folds.Length;i++)if(folds[i].Contains(point.X,point.Y))return cells.Length+i;
            return -1;
        }
        private bool CanClick(int id)
        {
            var settings=host.Settings[2];
            return id==0?host.Controls(2):id>0 && host.Available && settings.Loaded && !settings.Protected;
        }
        internal void Draw()
        {
            if(!Visible || !renderer.Refresh()){Close();return;}
            PrepareLayout();
            PrepareHint();
            renderer.Pass(matrix,bounds,paint);
        }
        private void PrepareLayout()
        {
            var targets=host.Reforge.Targets;
            var current=targets.Current;
            bool resources=skin!=renderer.Generation || resourceVersion!=targets.ResourceVersion;
            var next=host.Reforge.Availability;
            bool changed=!ReferenceEquals(availability,next) || session!=host.Runtime.Generation;
            bool rebuild=resources || !GeometryCurrent || changed || dirty;
            if(resources)
            {
                resourceVersion=targets.ResourceVersion;skin=renderer.Generation;measured=false;hint.Clear();
                labels[0]=HostProcessing.Names[2];
                sizes[0]=metrics.Measure(FontAssets.MouseText.Value,labels[0]);
            }
            if(changed)Project(next);
            if(showGrid && !measured)MeasureCatalog();
            if(changed || !ReferenceEquals(selection,current))
            {
                Summarize(current);
                selection=current;
            }
            if(rebuild)
            {
                session=host.Runtime.Generation;matrix=Main.UIScaleMatrix;screen=PlayerInput.OriginalScreenSize;
                armed=hover=-1;dirty=false;
                Layout();ready=true;
            }
        }

        private void Project(ReforgeAvailability next)
        {
            availability=next;
            top=0;Array.Clear(expanded,0,expanded.Length);
            int end=0;
            for(int i=0;i<Groups.Length;i++)
            {
                if(next!=null)
                    foreach(var option in Groups[i].Options)
                        if(next.Shows(option.Id))filtered[end++]=option.Id;
                starts[i+1]=end;
            }
            showGrid=end>0;
        }

        private void MeasureCatalog()
        {
#if DEBUG
            CatalogBuilds++;
#endif
            // Keep the full pack spelling in the hint. Fit the three equal
            // columns only once per resource revision, not on scroll or hover.
            var font=FontAssets.MouseText.Value;
            foreach(var group in Groups)
            foreach(var option in group.Options)
            {
                int id=option.Id;
                string name=Lang.prefix[id].Value;
                tips[id]=name+"  "+option.Effect;
                if(id==81)tips[id]+="\n"+Lang.prefix[84].Value+"  泰拉悠悠球专用，伤害 +17%，暴击 +8%";
                var size=metrics.Measure(font,name);
                if(size.Width*.65f>CellWidth-10)
                {
                    int count=0;
                    while(count<name.Length)
                    {
                        int next=count+(char.IsSurrogatePair(name,count)?2:1);
                        if(metrics.Measure(font,name.Substring(0,next)+"…").Width*.65f>CellWidth-10)break;
                        count=next;
                    }
                    name=name.Substring(0,count)+"…";
                    size=metrics.Measure(font,name);
                }
                labels[id]=name;sizes[id]=size;
            }
            measured=true;
        }
        private void Summarize(ProcessingOptions current)
        {
            var legacy=current.Names;
            tips[0]=HostProcessing.Help[2];
            if(availability!=null && !availability.HasTarget)
                tips[0]+="\n当前物品没有勾选可获得的前缀，连续重铸已暂停。";
            if(legacy.Count>0)tips[0]+=legacy.Count==1?"\n未识别的旧前缀："+legacy[0]:
                "\n未识别的旧前缀共 "+legacy.Count+" 项，例如 "+legacy[0];
            if(!showGrid)return;
            for(int i=0;i<Groups.Length;i++)
            {
                var group=Groups[i];int picked=0;
                if(Choices(i)<=Columns)continue;
                if(!expanded[i])
                    for(int j=starts[i]+Columns;j<starts[i+1];j++)
                        if(current.Prefixes.Contains(filtered[j]))picked++;
                foldTips[i]=expanded[i]?"收起后仍保留所有已选前缀":picked==0?"展开"+group.Title+"的其余前缀":
                    "展开"+group.Title+"的其余前缀，其中已选 "+picked+" 项";
            }
        }
        private F5Size MeasureHint(string text,float scale)
        {
            var size=metrics.Measure(FontAssets.MouseText.Value,text);
            return new F5Size(size.Width*scale,size.Height*scale,size.OffsetX*scale,size.OffsetY*scale);
        }
        private F5Element Button(int id,F5Rect rect)
        {
            var size=sizes[id];
            float scale=Math.Min(.8f,Math.Min((rect.Width-10)/Math.Max(1,size.Width),(rect.Height-7)/Math.Max(1,size.Height)));
            size=new F5Size(size.Width*scale,size.Height*scale,size.OffsetX*scale,size.OffsetY*scale);
            return new F5Element(F5ElementKind.Button,rect,labels[id],size,scale,F5Command.None);
        }
        private int Choices(int i) => starts[i+1]-starts[i];
        private int Entries(int i) => expanded[i]?Choices(i):Math.Min(Columns,Choices(i));
        private int Start(int group)
        {
            int row=0;
            for(int i=0;i<group;i++)row+=(Entries(i)+Columns-1)/Columns;
            return row;
        }
        private void Layout()
        {
#if DEBUG
            LayoutBuilds++;
#endif
            // Slot x50 y270, native hammer hit area ends at y325. Keep both
            // the switch and the rows below it, independent of the quote.
            var rect=new F5Rect(50,329,(float)Math.Ceiling(sizes[0].Width*.8f)+20,28);
            toggle=Button(0,rect);
            bounds=new F5Rect(0,0,screen.X/matrix.M11,screen.Y/matrix.M22);
            count=rows=maxTop=0;grid=default;
            Array.Clear(cells,0,cells.Length);Array.Clear(folds,0,folds.Length);Array.Clear(headings,0,headings.Length);
            if(!showGrid)return;
            int total=Start(Groups.Length);
            float y=rect.Bottom+4;
            int available=(int)(bounds.Height-y-16);
            rowHeight=30;
            rows=Math.Min(total,Math.Max(1,available/rowHeight));
            maxTop=total-rows;top=Math.Min(top,maxTop);
            grid=new F5Rect(rect.X,y,258,rows*rowHeight+8);
            for(int i=0;i<Groups.Length;i++)
            {
                // Repeat the heading on the first visible line of a section,
                // so scrolling through a long section never loses its owner.
                int first=Start(i)-top;
                if(Choices(i)==0 || first>=rows || Start(i+1)<=top)continue;
                float headingY=y+5+Math.Max(0,first)*rowHeight;
                headings[i]=new F5Rect(grid.X+8,headingY,38,rowHeight-2);
                if(Choices(i)>Columns)folds[i]=new F5Rect(grid.Right-31,headingY,24,rowHeight-2);
                for(int j=0;j<Entries(i);j++)
                {
                    int row=first+j/Columns;
                    if(row<0 || row>=rows)continue;
                    int id=filtered[starts[i]+j];
                    visible[count++]=id;
                    cells[id]=Button(id,new F5Rect(grid.X+47+j%Columns*(CellWidth+4),y+5+row*rowHeight,CellWidth,rowHeight-2));
                }
            }
        }
        private void PrepareHint()
        {
            hint.Hide();
            if(hover<0)return;
            int group=hover-cells.Length;
            var target=group>=0?folds[group]:hover==0?toggle.Rect:cells[hover].Rect;
            // Keep transient text beside the panel. It has no hit surface
            // and cannot occlude another row as the cursor moves down.
            var anchor=new F5Rect((showGrid?grid:target).Right+8,target.Bottom,0,0);
            hint.Prepare(group>=0?foldTips[group]:tips[hover],anchor,bounds,FontAssets.MouseText.Value,measureHint);
        }
        private void Paint()
        {
            renderer.Button(toggle,true,CanClick(0),!selection.Enabled,hover==0,armed==0);
            if(showGrid)PaintGrid();
            if(!hint.Visible)return;
            renderer.Panel(hint.Panel);
            for(int i=0;i<hint.Lines.Count;i++)renderer.Label(hint.Lines[i],hint.Panel.X+8,hint.Panel.Y+8);
        }
        private void PaintGrid()
        {
            renderer.Panel(grid);
            for(int i=0;i<Groups.Length;i++)
            {
                if(headings[i].Width==0)continue;
                renderer.Text(Groups[i].Title,headings[i],Color.LightSkyBlue,.78f);
                if(folds[i].Width>0)Triangle(folds[i],expanded[i],hover==cells.Length+i?Color.White:Color.Wheat);
            }
            for(int j=0;j<count;j++)
            {
                int id=visible[j];
                bool picked=selection.Prefixes.Contains(id);
                renderer.Button(cells[id],picked,CanClick(id),false,hover==id,armed==id);
            }
            if(maxTop>0)
            {
                float track=rows*rowHeight,thumb=Math.Max(8,track*rows/(rows+maxTop));
                renderer.Divider(new F5Rect(grid.Right-5,grid.Y+5+(track-thumb)*top/maxTop,3,thumb));
            }
        }
        // Draw the arrow from one native texel so it does not depend on a
        // resource pack providing triangle glyphs in its MouseText font.
        private static void Triangle(F5Rect rect,bool down,Color ink)
        {
            var center=new Vector2(rect.X+rect.Width/2,rect.Y+rect.Height/2);
            for(int i=0;i<6;i++)
            {
                var origin=down?new Vector2(i-6,i-3):new Vector2(i-3,i-6);
                var size=down?new Vector2(12-2*i,1):new Vector2(1,12-2*i);
                Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value,center+origin,new Rectangle(0,0,1,1),ink,0,Vector2.Zero,size,SpriteEffects.None,0);
            }
        }
        internal void RetireFailedPointer()
        {
            OwnsPointer = ConsumeLeft = ConsumeRight = leftTail = rightTail = ConsumeWheel = false;
        }
        internal void Close()
        {
            if(ready)renderer.Dispose();
            if(showGrid){Array.Clear(expanded,0,expanded.Length);top=0;}
            ready=showGrid=OwnsPointer=false;selection=null;availability=null;armed=hover=-1;
        }
    }
}
