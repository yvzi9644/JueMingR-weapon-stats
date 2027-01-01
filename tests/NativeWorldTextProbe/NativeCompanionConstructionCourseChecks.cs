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
        // The fixtures supply only the initial bank. Once dispatched,
        // every movement and placement belongs to the real worker.
        private static void ConstructionRuns(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int left=61, floor=83;
            void Prepare(float start,int sign)
            {
                Call(host,"ClearProjection");
                for(int x=42;x<149;x++)
                    for(int y=54;y<96;y++) Main.tile[x,y].ClearEverything();
                foreach(var item in body.inventory)
                    if(item.type==ItemID.Wood) item.TurnToAir();
                body.inventory[12].SetDefaults(ItemID.Wood);
                body.inventory[12].stack=100;
                body.armor[3]=new Item();
                body.miscEquips[3]=new Item();
                body.miscEquips[4]=new Item();
                body.Bottom=new Vector2(start*16,floor*16);
                owner.Bottom=body.Bottom+new Vector2(sign*32,0);
                other.Bottom=body.Bottom-new Vector2(sign*48,0);
                foreach(var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
            }
            CaptureCell Wood(int x,int y=0,int slope=0) => new CaptureCell
                { X=x,Y=y,Layers=CaptureLayer.Tile,TileType=TileID.WoodBlock,Slope=(byte)slope };
            bool Present(int x,int y) => Main.tile[x,y].active() && Main.tile[x,y].type==TileID.WoodBlock;
            void Run(CaptureCell[] cells,int top,int direction)
            {
                Place(context,host,input,Asset(host,cells),left,top);
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int last=0,done=0,doneLeft=0,moving=0,crossings=0,side=0,t=0;
                float distance=0;
                int cadence=(int)(body.inventory[12].useTime*body.tileSpeed);
                var navigator=Get(Get(actor,"Behavior"),"Navigator");
                while(GetOptional(actor,"TaskWork")!=null && ++t<6000)
                {
                    var at=body.Bottom;
                    long inspected=(long)Get(order,"Inspected");
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    float delta=Vector2.Distance(at,body.Bottom);
                    distance+=delta;
                    Require(delta<32 && (long)Get(order,"Inspected")-inspected<=16,"bounded native worker and discovery step");
                    if(direction!=0)
                    {
                        if(done>0 && done<cells.Length && (body.Bottom.X-at.X)*direction>0) moving++;
                        if(done<cells.Length && Present(left+(direction>0 ? done : cells.Length-1-done),top))
                        {
                            Require(last==0 || t-last==cadence,"newly supported wood keeps native cadence across movement");
                            done++;
                            last=t;
                        }
                    }
                    else if(100-body.inventory[12].stack>done)
                    {
                        // Observe actual new blocks, not dispatch guesses
                        // or intermediary half bricks in a hammer cycle.
                        int leftDone=cells.Count(c=>c.X<20 && Present(left+c.X,top+c.Y));
                        int nextSide=leftDone>doneLeft ? -1 : 1;
                        if(side!=0 && nextSide!=side) crossings++;
                        side=nextSide;
                        doneLeft=leftDone;
                        done++;
                    }
                    if((int)Get(navigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"COMPANION course direction={direction} done={done}/{cells.Length} ticks={t} moving={moving} crossings={crossings} tiles={distance/16:F1}");
                Require(done==cells.Length && body.inventory[12].stack==100-done &&
                    cells.All(c=>Present(left+c.X,top+c.Y) && Main.tile[left+c.X,top+c.Y].slope()==c.Slope) &&
                    (string)Get(job,"State")=="succeeded" && Scene(host).Length==0,"real material, shape and completion");
                Require(direction!=0 ? moving>=(done-1)*cadence-5 : crossings==1,
                    "retain walking through cooldown and finish each connected face before crossing");
                Require(GetOptional(actor,"TaskWorldHand")==null && GetOptional(actor,"TaskTravel")==null && following(),
                    "release motion and hand when the course ends");
                Step(context,input);
            }
            foreach(int dir in new[]{-1,1})
            {
                int length=dir<0 ? 40 : 31;
                int start=dir<0 ? left+length : left-1;
                Prepare(start+.5f-2*dir,dir);
                for(int x=45;x<149;x++) if((x-start)*dir<=0) NativeToolsChecks.Tile(x,floor,TileID.WoodBlock);
                Run(Enumerable.Range(0,length).Select(i=>Wood(i)).ToArray(),floor,dir);
            }
            Prepare(left+18.5f,1);
            for(int x=10;x<=32;x++) NativeToolsChecks.Tile(left+x,floor,TileID.WoodBlock);
            body.inventory[8].SetDefaults(ItemID.LunarHamaxeSolar);
            var edges=new List<CaptureCell>();
            for(int y=0;y<10;y++)
            {
                edges.Add(Wood(y,y,4));
                edges.Add(Wood(y+1,y));
                edges.Add(Wood(42-y,y,3));
                edges.Add(Wood(41-y,y));
            }
            Run(edges.ToArray(),floor-10,0);
            body.inventory[8].TurnToAir();
            // The middle deck is continuous. The only route to the
            // underside passes through the roof, then outside the wall.
            // No target, body or velocity is changed after dispatch.
            Prepare(left+24.5f,-1);
            body.miscEquips[3]=new Item(ItemID.WitchBroom);
            var room=new List<CaptureCell>();
            const int roof=floor-10;
            // A short bank blocks a straight walk, but the open sky
            // between the bank and the eaves allows the broom to exit.
            // Supply it explicitly, independent of earlier rail fixtures.
            for(int x=42;x<45;x++) for(int y=floor+3;y<96;y++)
                NativeToolsChecks.Tile(x,y,TileID.Dirt);
            for(int x=45;x<149;x++) NativeToolsChecks.Tile(x,floor+9,TileID.Stone);
            for(int y=0;y<=18;y++)
                for(int x=0;x<=48;x++)
                {
                    bool built=y==0 && (x<23 || x>25) ||
                        y>0 && y<10 && (x==3 || x==45) || y==10 && x>=3 && x<=45;
                    if (!built && !(y>10 && x>=12 && x<18)) continue;
                    room.Add(Wood(x,y));
                    if (built) NativeToolsChecks.Tile(left+x,roof+y,TileID.WoodBlock);
                }
            Place(context,host,input,Asset(host,room.ToArray()),left,roof);
            var deckOrder=dispatch();
            var deckJob=Get(actor,"TaskWork");
            var deckNavigator=Get(Get(actor,"Behavior"),"Navigator");
            int ticks=0;
            bool above=false,below=false;
            while(GetOptional(actor,"TaskWork")!=null && ++ticks<2400)
            {
                long inspected=(long)Get(deckOrder,"Inspected");
                var before=body.Bottom;
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                above|=body.Bottom.Y<roof*16 && body.mount.Active;
                below|=above && body.Bottom.Y>(floor+5)*16;
                Require(Vector2.Distance(before,body.Bottom)<32 && (long)Get(deckOrder,"Inspected")-inspected<=16,
                    "use real movement and the ordinary page budget on both sides of the deck");
                if((int)Get(deckNavigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }
            Console.WriteLine($"COMPANION lower fill ticks={ticks} above={above} below={below} debit={100-body.inventory[12].stack}");
            Require(below && body.inventory[12].stack==52 && room.All(c=>Present(left+c.X,roof+c.Y)) &&
                (string)Get(deckJob,"State")=="succeeded" && Scene(host).Length==0 && following(),
                "use the roof opening to finish the lower face");
            if(body.mount.Active) body.mount.Dismount(body);
            for(int x=42;x<45;x++) for(int y=floor+3;y<96;y++)
                Main.tile[x,y].ClearEverything();
            body.miscEquips[3]=new Item();
            body.inventory[12].TurnToAir();
            ConstructionRoutes(context,host,input,actor,owner,body,other,dispatch,following);
        }
    }
}
