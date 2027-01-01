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
        // Reconstruct only the normalized content. Keep the capture's positive object IDs,
        // raw platform connection variants, overlapping layers and chair directions.
        private static void ConstructionHouse(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int left=65, top=75, width=13, height=11, floor=top+height;
            var cells=new CaptureCell[width*height];
            var objects=new List<CaptureObject>();
            void Add(int x,int y,ushort type,int w=1,int h=1,int variant=0,int alternate=0,int facing=0)
            {
                int id=objects.Count+1;
                objects.Add(new CaptureObject { Id=id,X=x,Y=y,Width=w,Height=h,Type=type,Reliable=true,
                    Alternate=alternate,Direction=facing,OriginY=h-1,PlacementStyle=variant,RandomVariant=variant });
                for (int i=0;i<w;i++)
                for (int j=0;j<h;j++)
                {
                    ref var cell=ref cells[(y+j)*width+x+i];
                    cell.ObjectId=id; cell.Layers|=CaptureLayer.Tile; cell.TileType=type;
                    cell.FrameX=(short)(18*(variant+i)); cell.FrameY=(short)(18*j);
                }
            }
            for (int y=0;y<height;y++)
            for (int x=0;x<width;x++)
            {
                cells[y*width+x]=new CaptureCell { X=x,Y=y };
                if (y==0 || x%4==0) Add(x,y,TileID.Platforms,variant:y>0 ? 5 : x==width-1 ? 1 : 0);
                else { cells[y*width+x].Layers=CaptureLayer.Wall; cells[y*width+x].WallType=4; }
            }
            for (int x=1;x<width;x+=4)
            {
                Add(x+1,1,TileID.Torches,alternate:3);
                Add(x,10,TileID.WorkBenches,w:2);
                int right=x==9 ? 1 : 0;
                Add(x+2,9,TileID.Chairs,h:2,variant:right,alternate:right,facing:right+1);
            }
            Require(objects.Count==62 && cells.Count(c=>c.TileType==TileID.Platforms && c.ObjectId>0)==53,
                "all independent and connected platforms retain object identity");
            var summary=new CaptureSummary { Width=width,Height=height,ContentCount=cells.Length };
            var window=new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(),Guid.NewGuid(),"house",1,1),1,
                summary,new BlueprintProjectionBounds(0,0,width,height),cells,objects.ToArray());
            var entry=NativeBlueprintProjectionVisualChecks.Save((LibraryState)Get(host,"Library"),window);
            var navigator=Get(Get(actor,"Behavior"),"Navigator");
            var materials=new[]{ItemID.WoodPlatform,ItemID.WoodWall,ItemID.WorkBench,ItemID.WoodenChair,ItemID.Torch};
            void Build(string label,bool partial=false,bool equipped=true,bool surrounding=false)
            {
                Call(host,"ClearProjection");
                Call(host,"SetSameTypeReplacement",false);
                Call(host,"SetRemoveConflicts",false);
                ushort[] ground={2,2,2,2,2,2,2,179,179,179,179,179,179,0,0,7,7};
                for (int x=42;x<155;x++)
                for (int y=46;y<=floor+8;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y>=floor) NativeToolsChecks.Tile(x,y,
                        y==floor && x>=left-2 && x<=left+14 ? ground[x-left+2] : TileID.Dirt);
                    else if (surrounding && y>=top && (x==left-7 || x==left+16))
                        NativeToolsChecks.Tile(x,y,TileID.Platforms);
                }
                bool Furniture(CaptureCell c) => c.TileType==TileID.WorkBenches || c.TileType==TileID.Chairs;
                if (partial) foreach (var c in cells)
                {
                    if (Furniture(c)) NativeToolsChecks.Tile(left+c.X,top+c.Y,c.TileType);
                    var tile=Main.tile[left+c.X,top+c.Y];
                    if (c.Y>=5) tile.wall=c.WallType;
                    if (!Furniture(c)) continue;
                    tile.frameX=c.FrameX; tile.frameY=c.FrameY;
                }
                foreach (var piece in body.inventory) if (materials.Any(t=>t==piece.type)) piece.TurnToAir();
                for (int i=0;i<materials.Length;i++)
                {
                    body.inventory[12+i].SetDefaults(materials[i]);
                    body.inventory[12+i].stack=100;
                }
                body.armor[3]=new Item(equipped ? ItemID.LongRainbowTrailWings : 0);
                body.armor[4]=new Item(equipped ? ItemID.TerrasparkBoots : 0);
                body.miscEquips[3]=new Item(equipped ? ItemID.WitchBroom : 0);
                body.miscEquips[4]=new Item(equipped ? ItemID.SpookyHook : 0);
                owner.Bottom=new Vector2((left-1.75f)*16,floor*16);
                other.Bottom=new Vector2((left-5)*16,floor*16);
                body.Bottom=new Vector2((left+(surrounding ? 0.5f : 6.5f))*16,floor*16);
                owner.velocity=body.velocity=other.velocity=Vector2.Zero;
                foreach (var p in new[]{owner,body,other}) p.fallStart=p.fallStart2=(int)(p.position.Y/16f);
                int Score() => cells.Sum(c=>
                {
                    var tile=Main.tile[left+c.X,top+c.Y];
                    return (c.WallType!=0 && tile.wall==c.WallType ? 1 : 0) +
                        (c.ObjectId>0 && tile.active() && tile.type==c.TileType &&
                        (c.TileType!=TileID.Platforms || tile.frameY==0) &&
                        (!Furniture(c) || tile.frameX==c.FrameX && tile.frameY==c.FrameY) ? 1 : 0);
                });
                Require(Score()==(partial ? 66 : 0),"initial house progress "+Score());
                Place(context,host,input,entry,left,top);
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0;
                long peak=0;
                bool climbed=false, highUse=false;
                int direction=0, turns=0, idle=0, longest=0;
                float extreme=body.Bottom.X, distance=0;
                int last=Score();
                while (GetOptional(actor,"TaskWork")!=null && steps++<9000)
                {
                    long before=(long)Get(order,"Inspected");
                    var position=body.position;
                    Step(context,input);
                    Require(body.position==position && !(bool)Get(order,"Recalling"),label+" native travel");
                    var hand=GetOptional(actor,"TaskWorldHand");
                    body.Update(body.whoAmI);
                    if (hand!=null && (bool)Get(hand,"Submitted") && (uint)Get(hand,"NativeAt")==Main.GameUpdateCount)
                    {
                        Require((string)Get(hand,"Operation")!="hammer",label+" no repair of a flat platform");
                        if (((Point)Get(hand,"Point")).Y==top && body.Bottom.Y<floor*16) highUse=true;
                    }
                    int progress=Score();
                    Require(progress>=last,label+" no loss of completed layers");
                    idle=progress==last ? idle+1 : 0;
                    last=progress;
                    longest=Math.Max(longest,idle);
                    distance+=Vector2.Distance(position,body.position)/16;
                    int sign=Math.Sign(body.Bottom.X-extreme);
                    if (sign==direction) extreme=body.Bottom.X;
                    else if (Math.Abs(body.Bottom.X-extreme)>=3*16)
                    {
                        if (direction!=0) turns++;
                        direction=sign;
                        extreme=body.Bottom.X;
                    }
                    other.Update(other.whoAmI);
                    peak=Math.Max(peak,(long)Get(order,"Inspected")-before);
                    if (!climbed && body.velocity.Y==0 && body.Bottom.Y<floor*16)
                    {
                        int row=(int)(body.Bottom.Y/16);
                        for (int x=body.Hitbox.Left/16;x<=(body.Hitbox.Right-1)/16;x++)
                            if (x>=left && x<left+width && row>=top && Main.tile[x,row].active() &&
                                Main.tile[x,row].type==TileID.Platforms) climbed=true;
                    }
                    if ((int)Get(navigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                }
                int[] debit=materials.Select((_,i)=>100-body.inventory[12+i].stack).ToArray();
                Console.WriteLine($"COMPANION house {label} done={Score()}/158 platform={climbed} roof={highUse} turns={turns} distance={distance:F1} idle={longest} debit={string.Join(",",debit)} steps={steps} feet={body.Bottom} peak={peak} inspected={Get(order,"Inspected")} state={Get(job,"State")} gaps={Get(order,"Gaps")}");
                Require(Score()==158 && debit.SequenceEqual(partial ? new[]{53,36,0,0,3} : new[]{53,90,3,3,3}),
                    label+" all layers and honest material costs");
                // Jumping or hovering can now finish the roof before landing.
                // Prove an elevated native use and count actual travel, not
                // just a successful final projection or a selected waypoint.
                Require(highUse && longest<300 && turns<16 && distance<220,label+" sustained local roof work");
                Require((string)Get(job,"State")=="succeeded" && Scene(host).Length==0 &&
                    GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && following() && peak<=16,label+" bounded completion");
            }
            void BuildScaffold()
            {
                // The top of this scaffold is beyond a floor jump plus ordinary
                // reach. A plain worker has to stand on its own new platforms.
                const int levels=18;
                Call(host,"ClearProjection");
                for (int x=42;x<155;x++)
                for (int y=46;y<=floor+8;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y>=floor) NativeToolsChecks.Tile(x,y,TileID.Dirt);
                }
                var tower=Enumerable.Range(0,levels).Select(y=>new CaptureCell { X=0,Y=y,ObjectId=y+1,
                    TileType=TileID.Platforms,Layers=CaptureLayer.Tile }).ToArray();
                var parts=tower.Select(c=>new CaptureObject { Id=c.ObjectId,X=0,Y=c.Y,Width=1,Height=1,
                    Type=TileID.Platforms,Reliable=true }).ToArray();
                var scaffold=NativeBlueprintProjectionVisualChecks.Save((LibraryState)Get(host,"Library"),
                    new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(),Guid.NewGuid(),"tower",1,1),1,
                        new CaptureSummary { Width=1,Height=levels,ContentCount=levels },
                        new BlueprintProjectionBounds(0,0,1,levels),tower,parts));
                if (body.mount.Active) body.mount.Dismount(body);
                body.armor[3].TurnToAir(); body.armor[4].TurnToAir();
                body.miscEquips[3].TurnToAir(); body.miscEquips[4].TurnToAir();
                owner.Bottom=new Vector2((left-2)*16,floor*16);
                other.Bottom=new Vector2((left-5)*16,floor*16);
                body.Bottom=new Vector2((left+.5f)*16,floor*16);
                owner.velocity=body.velocity=other.velocity=Vector2.Zero;
                foreach (var p in new[]{owner,body,other}) p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                body.inventory[12].SetDefaults(ItemID.WoodPlatform);
                body.inventory[12].stack=100;
                Place(context,host,input,scaffold,left,floor-levels);
                var jobTower=dispatch();
                var work=Get(actor,"TaskWork");
                bool landed=false;
                int climbSteps=0;
                while (GetOptional(actor,"TaskWork")!=null && climbSteps++<3000)
                {
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    int row=(int)(body.Bottom.Y/16);
                    if (row>=floor-levels && row<floor && body.velocity.Y==0 && body.Bottom.Y==row*16 &&
                        body.Hitbox.Right>left*16 && body.Hitbox.Left<(left+1)*16 && Main.tile[left,row].active() &&
                        Main.tile[left,row].type==TileID.Platforms) landed=true;
                    if ((int)Get(navigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                }
                Console.WriteLine($"COMPANION tower steps={climbSteps} landed={landed} debit={100-body.inventory[12].stack} feet={body.Bottom} gaps={Get(jobTower,"Gaps")}");
                Require(landed && (string)Get(work,"State")=="succeeded" && following() && body.inventory[12].stack==100-levels && Scene(host).Length==0 &&
                    tower.All(c=>Main.tile[left,floor-levels+c.Y].active() && Main.tile[left,floor-levels+c.Y].type==TileID.Platforms),
                    "ordinary jumps from newly built platforms complete the tower");
            }
            BuildScaffold();
            Build("fresh");
            Build("resume",partial:true);
            Build("plain",equipped:false);
            Build("neighbors",surrounding:true);

            // Exercise the real capture path too. The same IDs must allow
            // native hammering after placement without replacing the tiles.
            for (int x=left;x<left+3;x++)
            {
                Main.tile[x,floor-1].ClearEverything();
                Require(WorldGen.PlaceTile(x,floor-1,TileID.Platforms,mute:true,forced:true,plr:0),"platform capture source");
            }
            WorldGen.SlopeTile(left,floor-1,1);
            WorldGen.SlopeTile(left+1,floor-1,2);
            WorldGen.PoundTile(left+2,floor-1);
            WorldGen.SquareTileFrame(left+1,floor-1);
            var library=(LibraryState)Get(host,"Library");
            var stairs=NativeBlueprintWorldMatchChecks.CaptureCompletionAsset(context,host,input,library,
                ()=>Step(context,input),left,floor-1,3,1,"施工平台锤形");
            var saved=OpenCapturedAppearance(library,stairs);
            Require(saved.Objects.Count==3 && saved.Objects.All(o=>o.Id>0 && o.Reliable),"positive captured stair identities");
            for (int x=left;x<left+3;x++) Main.tile[x,floor-1].ClearEverything();
            body.Bottom=new Vector2((left+5.5f)*16,floor*16);
            body.velocity=Vector2.Zero;
            body.fallStart=body.fallStart2=(int)(body.position.Y/16);
            body.inventory[7].SetDefaults(ItemID.Pwnhammer);
            void Stairs(string expected,int debit)
            {
                int stock=body.inventory[12].stack;
                dispatch();
                var work=Get(actor,"TaskWork");
                for (int n=0;n<1600 && GetOptional(actor,"TaskWork")!=null;n++)
                {
                    Step(context,input);
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                }
                Require((string)Get(work,"State")==expected && stock-body.inventory[12].stack==debit,
                    "captured platform stock and completion "+expected);
                if (debit==0) return;
                Require(Scene(host).Length==0 && Main.tile[left,floor-1].slope()==1 && Main.tile[left+1,floor-1].slope()==2 &&
                    Main.tile[left+2,floor-1].halfBrick() && Enumerable.Range(left,3).All(x=>
                        Main.tile[x,floor-1].frameY==18*body.inventory[12].placeStyle),"native platform material and shape");
            }
            Place(context,host,input,stairs,left,floor-1);
            Stairs("succeeded",3);
            for (int x=left;x<left+3;x++) Main.tile[x,floor-1].ClearEverything();
            body.inventory[12].SetDefaults(ItemID.BonePlatform);
            body.inventory[12].stack=10;
            Place(context,host,input,stairs,left,floor-1);
            Stairs("partial",0);
            Call(host,"SetReplacementCategories",4095);
            Call(host,"SetSameTypeReplacement",true);
            Stairs("succeeded",3);
        }
    }
}
