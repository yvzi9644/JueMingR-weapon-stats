using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Synthetic shell. No player files or native controls are supplied.
        // Leave a single platform absent or flat against the left post. A
        // route to it first leads away from the site of the hammer stroke.
        private static void ConstructionRoutes(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following)
        {
            const int left=55, top=73, width=87, height=23, floor=top+height;
            var navigator=Get(Get(actor,"Behavior"),"Navigator");
            var saved=new Tile[160,71];
            double surface=Main.worldSurface;
            for(int x=20;x<180;x++) for(int y=36;y<=106;y++)
            {
                saved[x-20,y-36]=Main.tile[x,y];
                Main.tile[x,y]=new Tile();
            }
            var hammer=body.inventory[8];
            var stock=body.inventory[12];
            var hook=body.miscEquips[4];
            var wings=body.armor[3];
            try
            {
                Main.worldSurface=40;
                Run(17,0,43,false);
                Run(18,0,43,true);
                Run(18.5f,0,53,false);
                Run(18.5f,14,43,false);
                Run(17,0,43,true,recess:true);
                Run(24.42f,14,43,true,recess:true,fromDeck:true);
            }
            finally
            {
                Main.worldSurface=surface;
                body.inventory[8]=hammer;
                body.inventory[12]=stock;
                body.miscEquips[4]=hook;
                body.armor[3]=wings;
                for(int x=20;x<180;x++) for(int y=36;y<=106;y++)
                    Main.tile[x,y]=saved[x-20,y-36];
            }

            void Run(float start, int level, int inlet, bool missing, bool recess=false, bool fromDeck=false)
            {
                Call(host,"ClearProjection");
                for(int x=20;x<180;x++) for(int y=36;y<=106;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if(y>=floor) NativeToolsChecks.Tile(x,y,TileID.Dirt);
                }
                var cells=new List<CaptureCell>();
                var objects=new List<CaptureObject>();
                void Add(int x,int y,bool platform=false,int slope=0)
                {
                    int id=0;
                    if(platform)
                    {
                        id=objects.Count+1;
                        objects.Add(new CaptureObject { Id=id,X=x,Y=y,Width=1,Height=1,Type=TileID.Platforms,Reliable=true });
                    }
                    ushort type=platform ? TileID.Platforms : TileID.WoodBlock;
                    cells.Add(new CaptureCell { X=x,Y=y,Layers=CaptureLayer.Tile,TileType=type,ObjectId=id,Slope=(byte)slope });
                    bool target=x==20 && y==17;
                    if(target && missing) return;
                    NativeToolsChecks.Tile(left+x,top+y,type);
                    if(!target) Main.tile[left+x,top+y].slope((byte)slope);
                }
                for(int x=0;x<width;x++) Add(x,0,Math.Abs(x-inlet)<=1,x==0?4:x==86?3:0);
                for(int y=1;y<=14;y++)
                {
                    Add(y,y,false,4); Add(y+1,y);
                    Add(86-y,y,false,3); Add(85-y,y);
                }
                for(int x=16;x<=70;x++) Add(x,14,x>=20 && x<=66);
                for(int y=1;y<height;y++) if(y!=14) Add(43,y,true);
                foreach(int y in new[]{8,11}) for(int x=45;x<=70;x++) Add(x,y,true);
                for(int y=15;y<=18;y++) { Add(20,y,true,1); Add(66,y,true,2); }
                for(int y=15;y<=19;y++) { Add(19,y); Add(67,y); }
                for(int y=20;y<=22;y++) { Add(15,y); Add(71,y); Add(16,y,true); Add(70,y,true); }
                for(int x=15;x<19;x++) { Add(x,19); Add(86-x,19); }
                // The left recess offers a legal but poorly connected slope
                // right below the roof. A capped route to it must leave the
                // open side available without resetting the arrival clock.
                if(recess)
                {
                    Add(15,15,false,4);
                    Add(15,18,false,2);
                    Add(20,19,true);
                }
                else Add(20,19,false,4);
                Add(66,19,false,3); Add(21,19); Add(65,19);
                foreach(int x in new[]{29,34,52,57,62}) for(int y=15;y<height;y++) Add(x,y,true);
                var view=new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(),Guid.NewGuid(),"shaft",1,1),1,
                    new CaptureSummary{Width=width,Height=height,ContentCount=cells.Count},new BlueprintProjectionBounds(0,0,width,height),
                    cells.OrderBy(c=>c.Y*width+c.X).ToArray(),objects.ToArray());
                var entry=NativeBlueprintProjectionVisualChecks.Save((LibraryState)Get(host,"Library"),view);
                body.inventory[8]=new Item(ItemID.LunarHamaxeSolar);
                body.inventory[12]=new Item(ItemID.WoodPlatform) { stack=2 };
                body.miscEquips[4]=fromDeck ? new Item() : new Item(inlet==43 ? ItemID.GrapplingHook : ItemID.SpookyHook);
                if(fromDeck) body.armor[3]=new Item(ItemID.LongRainbowTrailWings);
                body.Bottom=new Vector2((left+start)*16,(top+level)*16);
                owner.Bottom=new Vector2((left+41.5f)*16,(top+14)*16);
                other.Bottom=new Vector2((left-7)*16,floor*16);
                foreach(var player in new[]{body,owner,other})
                {
                    player.velocity=Vector2.Zero;
                    player.fallStart=player.fallStart2=(int)(player.position.Y/16);
                }
                Place(context,host,input,entry,left,top);
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int ticks=0,stationary=0,longest=0;
                bool passed=false;
                while(GetOptional(actor,"TaskWork")!=null && ++ticks<1000)
                {
                    long inspected=(long)Get(order,"Inspected");
                    var before=body.Bottom;
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    Require(Vector2.Distance(before,body.Bottom)<32 && (long)Get(order,"Inspected")-inspected<=16,
                        "continuous physical descent within ordinary inspection budget");
                    bool atEntry=Math.Abs(body.Bottom.X/16-left-inlet)<=2 && Math.Abs(body.Bottom.Y/16-top)<.1f;
                    passed|=Math.Abs(body.Bottom.X/16-left-inlet)<=2 && body.Bottom.Y/16-top>0.5f;
                    if(fromDeck)
                    {
                        // A lower platform exactly one native range below
                        // requires leaving the current deck before use.
                        atEntry=Math.Abs(body.Bottom.Y/16-top-level)<.1f;
                        passed|=Math.Abs(body.Bottom.X/16-left-start)<1 && body.Bottom.Y/16-top-level>.05f;
                    }
                    stationary=atEntry && body.Bottom==before ? stationary+1 : 0;
                    longest=Math.Max(longest,stationary);
                    if((int)Get(navigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"COMPANION route start={start},{level} inlet={inlet} missing={missing} recess={recess} ticks={ticks} still={longest} passed={passed} stock={body.inventory[12].stack}");
                Require((level!=0 && !fromDeck || passed) && longest<45 && (string)Get(job,"State")=="succeeded" && Scene(host).Length==0 &&
                    cells.Count==(recess ? 355 : 353) && cells.All(c=>Main.tile[left+c.X,top+c.Y].active() &&
                        Main.tile[left+c.X,top+c.Y].type==c.TileType && Main.tile[left+c.X,top+c.Y].slope()==c.Slope) &&
                    body.inventory[12].stack==(missing ? 1 : 2) && following() &&
                    GetOptional(actor,"TaskWorldHand")==null && GetOptional(actor,"TaskTravel")==null,
                    "align at the entrance without waiting for a stalled route, complete the real platform and release work");
            }
        }
    }
}
