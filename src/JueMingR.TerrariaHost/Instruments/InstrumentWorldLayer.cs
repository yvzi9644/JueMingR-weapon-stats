using System;
using JueMingR.Features.Instruments;
using JueMingR.TerrariaHost.Guidance;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.Instruments
{
    // All positions after projection are physical pixels. The Game layer has
    // already begun its zoomed sprite batch, so undo only zoom for submission.
    internal sealed class InstrumentWorldLayer
    {
        private static readonly string[] Notes = { "C","C#","D","D#","E","F","F#","G","G#","A","A#","B" };
        private static readonly string[] Chords = { "G","Am","Bm","C","D","Em" };
        private static readonly string[] Drums = { "底鼓","低嗵鼓","中嗵鼓","高嗵鼓","小鼓","落地嗵鼓","闭合踩镲","踩镲","镲 1","镲 2" };
        private static readonly Color Cyan = new Color(141,239,255), Gold = new Color(255,222,103);
        private readonly GuidanceText[] ticks = new GuidanceText[25];
        private readonly string[] names = new string[25];
        private readonly float[] edges = new float[26];
        private readonly GuidanceText preview = new GuidanceText(), played = new GuidanceText();
        private readonly Vector2[] circle = new Vector2[129];
        private Texture2D sector;
        private int item, notes, count;
        private int previewKey = int.MinValue, playedKey = int.MinValue;
        private string previewCaption, playedCaption;
        private Matrix inverse;
        private Vector2 center;
        private float radius, ui;
#if DEBUG
        internal int AtlasBuilds { get; private set; }
        internal int Draws { get; private set; }
        internal int TextBuilds => preview.Layouts + played.Layouts;
#endif
        internal InstrumentWorldLayer()
        {
            for(int i=0;i<ticks.Length;i++)ticks[i]=new GuidanceText();
            for(int i=0;i<circle.Length;i++)
                circle[i]=new Vector2((float)Math.Cos(i*Math.PI/64),(float)Math.Sin(i*Math.PI/64));
        }

        internal void Clear()
        {
            item=0;
            var texture=sector;sector=null;
            texture?.Dispose();
        }

        internal void Draw(HostInstrumentGuide guide)
        {
            if(!guide.GuideEnabled || !WorldRangeView.TryCreate(out var view) ||
                !InstrumentFrame.TryRead(guide.Player,out var frame))
            {
                guide.Strikes.Clear();Clear();return;
            }
            bool active=guide.Strikes.TryRead(frame,out var hit);
            Render(view,frame,active,hit);
        }

        private void Render(WorldRangeView view, InstrumentFrame frame, bool active, InstrumentFrame hit)
        {
            center=view.Project(frame.Origin);radius=frame.Radius*view.Zoom;
            if(!(radius>0) || float.IsInfinity(radius))return;
            inverse=Matrix.Invert(Main.GameViewMatrix.ZoomMatrix);
            ui=MathHelper.Clamp(Main.UIScaleMatrix.M11,.75f,2);
            var mouse=view.Project(frame.Mouse);
            var point=active?view.Project(hit.Mouse):mouse;
            if(item!=frame.ItemType || notes!=frame.Notes || sector==null || sector.IsDisposed ||
                sector.GraphicsDevice!=Main.spriteBatch.GraphicsDevice)Prepare(frame);
#if DEBUG
            Draws++;
#endif
            bool distinct=active && Vector2.DistanceSquared(mouse,point)>16;
            float cap=radius*edges[count];
            if(center.X+cap>=0 && center.X-cap<=Main.screenWidth && center.Y+cap>=0 && center.Y-cap<=Main.screenHeight)
            {
                PaintWheel();
                if(!active || distinct)Highlight(frame.Pitch,Cyan);
                if(active)Highlight(hit.Pitch,Gold);
                Scale(mouse,frame.Pitch.Index,active?hit.Pitch.Index:-1);
            }
            if(!active || distinct)Pointer(view,mouse,Color.White,9);
            if(active)Pointer(view,point,Gold,13);
            Rectangle reserved=Rectangle.Empty;
            if(active)reserved=Caption(played,hit,point,true,reserved);
            if(!active || distinct)Caption(preview,frame,mouse,false,reserved);
        }

        private void Prepare(InstrumentFrame frame)
        {
            Clear();item=frame.ItemType;notes=frame.Notes;
            previewKey=playedKey=int.MinValue;
            count=InstrumentPitch.Count(item,notes);
            for(int i=0;i<=count;i++)edges[i]=InstrumentPitch.Boundary(item,notes,i);
            for(int i=0;i<count;i++)
            {
                int shift=(int)Math.Round(24.0*i/(count-1));
                names[i]=count==6?Chords[i]:count==10?Drums[i]:item==1305?(shift-12).ToString("+0;-0;0"):
                    Notes[shift%12]+((item==507?5:4)+shift/12);
            }
            PrepareSector();
        }

        // A fixed 1/32 sector covers all screen sizes. Its upper half carries
        // the low-opacity palette, the lower half a white mask sliced by note.
        // Curved caps of neighbouring masks have separate padded source rows.
        // No screen-sized buffer, batch restart or texture upload on a hover.
        private const int Side=512, Half=52, Width=Side+25*10+4;
        private readonly Rectangle[] masks=new Rectangle[25];
        private void PrepareSector()
        {
            int height=Half*4;
            var colors=new Color[Width*height];
            for(int i=0;i<count;i++)
            {
                int start=(int)(edges[i]*Side)-4, end=(int)Math.Ceiling(edges[i+1]*Side)+2;
                masks[i]=new Rectangle(start+4+i*10,2*Half,end-start,2*Half);
            }
            double tangent=Math.Tan(Math.PI/32);
            for(int x=0;x<Side;x++)
            {
                double reach=(x+.5)*tangent;
                for(int y=0;y<Math.Ceiling(reach);y++)
                {
                    float r=(float)Math.Sqrt((x+.5)*(x+.5)+(y+.5)*(y+.5))/Side;
                    if(r>=edges[count])continue;
                    int i=0;
                    while(i+1<count && r>=edges[i+1])i++;
                    float t=item==494?r/edges[count]:i/(float)(count-1);
                    Color hue=t<.5f?Color.Lerp(new Color(81,164,255),new Color(107,220,163),t*2):
                        Color.Lerp(new Color(107,220,163),new Color(255,151,89),t*2-1);
                    float edge=(edges[i+1]-r)*Side;
                    bool boundary=item==494?i==count-1:edge<1.2f;
                    float weight=(float)Math.Min(1,reach-y);
                    Color tint=hue*((boundary && edge<1.2f?.45f:.078f)*weight);
                    int a=(Half+y)*Width+x,b=(Half-1-y)*Width+x;
                    colors[a]=colors[b]=tint;
                    int offset=2*Half*Width+4+i*10;
                    colors[a+offset]=colors[b+offset]=Color.White*weight;
                }
            }
            sector=new Texture2D(Main.spriteBatch.GraphicsDevice,Width,height);
            sector.SetData(colors);
#if DEBUG
            AtlasBuilds++;
#endif
        }
        private void PaintWheel()
        {
            Disk(new Rectangle(0,0,Side,2*Half),0,Color.White);
            if(item==494)Ring(center,edges[count]*radius*.5f,new Color(111,215,179)*.65f,1);
        }
        private void Disk(Rectangle source,int start,Color tint)
        {
            var position=Vector2.Transform(center,inverse);
            var origin=new Vector2(-start,Half);
            float scale=radius*inverse.M11/Side;
            for(int i=0;i<32;i++)
                Main.spriteBatch.Draw(sector,position,source,tint,i*MathHelper.TwoPi/32,origin,scale,SpriteEffects.None,0);
        }
        private void Highlight(InstrumentPitch pitch,Color tint)
        {
            if(item==494)
            {
                float distance=Math.Min(pitch.Ratio,edges[count])*radius;
                Ring(center,distance,tint*.22f,9);Ring(center,distance,tint,2);return;
            }
            int i=pitch.Index;
            Disk(masks[i],masks[i].X-4-i*10,tint*.21f);
            Ring(center,edges[i]*radius,tint,2);Ring(center,edges[i+1]*radius,tint,2);
        }

        private void Ring(Vector2 origin,float distance,Color tint,float width)
        {
            if(distance<1)return;
            int step=distance<24?8:distance<120?2:1;
            var previous=origin+circle[0]*distance;
            for(int i=step;i<circle.Length;i+=step)
            {
                var next=origin+circle[i]*distance;
                if(Math.Max(previous.X,next.X)>=-width && Math.Max(previous.Y,next.Y)>=-width &&
                    Math.Min(previous.X,next.X)<=Main.screenWidth+width && Math.Min(previous.Y,next.Y)<=Main.screenHeight+width)
                    Line(previous,next,tint,width);
                previous=next;
            }
        }

        private void Line(Vector2 start,Vector2 end,Color tint,float width)
        {
            var delta=end-start;
            Main.spriteBatch.Draw(TextureAssets.MagicPixel.Value,Vector2.Transform(start,inverse),new Rectangle(0,0,1,1),tint,
                (float)Math.Atan2(delta.Y,delta.X),new Vector2(0,.5f),
                new Vector2((delta.Length()+.4f)*inverse.M11,width*inverse.M22),SpriteEffects.None,0);
        }

        private void Pointer(WorldRangeView view,Vector2 point,Color tint,float size)
        {
            var a=center;var b=point;
            if(view.Clip(ref a,ref b,1))
            {
                float length=Vector2.Distance(a,b);
                if(length>size)
                {
                    var dir=(b-a)/length;
                    for(float d=14;d<length-size;d+=12)
                        Line(a+dir*d,a+dir*Math.Min(length-size,d+4),tint*.9f,1);
                }
            }
            Ring(point,size,Color.Black*.9f,3);Ring(point,size,tint,1);
        }

        private void Scale(Vector2 mouse,int current,int actual)
        {
            float side=mouse.X>=center.X?-1:1;
            float extent=radius*edges[count];
            if(side<0 && center.X<extent && Main.screenWidth-center.X>center.X ||
                side>0 && Main.screenWidth-center.X<extent && center.X>Main.screenWidth-center.X)side=-side;
            var end=center+new Vector2(extent*side,0);
            Line(center,end,Color.Black*.8f,3);Line(center,end,Color.White*.75f,1);
            var font=FontAssets.MouseText?.Value;
            if(font==null)return;
            float even=-1000,odd=-1000;
            for(int i=0;i<count;i++)
            {
                float offset=radius*((count==6 || count==10)?(edges[i]+edges[i+1])*.5f:edges[count]*i/(count-1));
                Vector2 pos=center+new Vector2(offset*side,0);
                bool emphasis=i==current || i==actual;
                Color ink=i==actual?Gold:i==current?Cyan:Color.White;
                float h=emphasis?8:4;
                Line(pos-new Vector2(0,h),pos+new Vector2(0,h),ink,emphasis?2:1);
                if(item==494 && i%12!=0)continue;
                var text=ticks[i];
                text.Prepare(font,names[i],.65f*ui,Main.screenWidth-16);
                bool up=i%2==1;
                if(offset-text.Width/2<(up?odd:even)+4)continue;
                if(up)odd=offset+text.Width/2;else even=offset+text.Width/2;
                float gap=offset<18?36*ui:11;
                Vector2 topLeft=pos+new Vector2(-text.Width/2,up?-text.Height-gap:gap);
                if(topLeft.X>=0 && topLeft.Y>=0 && topLeft.X+text.Width<=Main.screenWidth && topLeft.Y+text.Height<=Main.screenHeight)
                    text.Draw(Main.spriteBatch,topLeft,inverse,ink);
            }
        }

        private Rectangle Caption(GuidanceText text,InstrumentFrame frame,Vector2 point,bool strike,Rectangle reserved)
        {
            var font=FontAssets.MouseText?.Value;
            if(font==null)return Rectangle.Empty;
            // The note name can change even while the warning or rounded
            // cents stay the same. Include both parts of the caption.
            int cents=item==494?(int)Math.Round(frame.Pitch.Value*1200)-(frame.Pitch.Index-12)*100:0;
            int key=frame.Pitch.Index*256+cents+(frame.DrumReady?0:128);
            if(key!=(strike?playedKey:previewKey))
            {
                string value=names[frame.Pitch.Index];
                if(item==1305)value+=" 半音";
                if(item==507 || item==508 || item==494)value="约 "+value;
                if(item==494)value+="  "+cents.ToString("+0;-0;0")+" 音分";
                string message=(strike?"已触发  ":"预览  ")+value;
                if(!frame.DrumReady)message=value+" · 请站在鼓组上";
                if(strike){playedCaption=message;playedKey=key;}else{previewCaption=message;previewKey=key;}
            }
            text.Prepare(font,strike?playedCaption:previewCaption,.75f*ui,Main.screenWidth-40);
            float dx=text.Width/2+26,dy=text.Height/2+16;
            if(point.X+dx+text.Width/2>Main.screenWidth-10)dx=-dx;
            Vector2 pos=text.Clamp(point+new Vector2(dx,point.Y>2*dy?-dy:dy),Main.screenWidth,Main.screenHeight);
            var rect=new Rectangle((int)pos.X-6,(int)pos.Y-3,(int)text.Width+12,(int)text.Height+6);
            if(reserved.Intersects(rect))
            {
                rect.Y=reserved.Bottom+rect.Height+6<Main.screenHeight?reserved.Bottom+6:reserved.Top-rect.Height-6;
                pos.Y=rect.Y+3;
            }
            Line(new Vector2(rect.Left,rect.Center.Y),new Vector2(rect.Right,rect.Center.Y),new Color(46,50,120)*.93f,rect.Height);
            text.Draw(Main.spriteBatch,pos,inverse,strike?Gold:frame.DrumReady?Cyan:Color.LightSalmon);
            return rect;
        }
    }
}
