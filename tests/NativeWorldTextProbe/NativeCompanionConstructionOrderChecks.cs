using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void ConstructionOrder(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int left=72,floor=96;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var map=(RedRegionMap)Get(host,"redMap");
            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }
            void Begin(float x,int y)
            {
                Require(GetOptional(actor,"TaskWork")==null,"order fixture starts free");
                if (body.mount.Active) body.mount.Dismount(body);
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior
                    {Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false}),"order standby");
                Call(nav,"ResetPosition");
                foreach(var item in body.inventory.Concat(body.armor).Concat(body.miscEquips)) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                for(int i=44;i<146;i++)
                for(int j=48;j<110;j++)
                {
                    Main.tile[i,j].ClearEverything();
                    if(j>=floor) NativeToolsChecks.Tile(i,j,TileID.Dirt);
                }
                body.Bottom=new Vector2(x*16,y*16);
                owner.Bottom=new Vector2((left-1.75f)*16,floor*16);
                other.Bottom=new Vector2((left-10)*16,floor*16);
                foreach(var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
            }
            bool Run(string name,Action observe,byte[] expectedBase=null)
            {
                var feet=body.Bottom;
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                Require(body.Bottom==feet,"order accepts original feet");
                int ticks=0;
                int limit=expectedBase==null ? 96 : 16;
                long peak=0;
                object page=null;
                long Reads()=>(long)Get(order,"Inspected");
                while(GetOptional(actor,"TaskWork")!=null && ++ticks<=6000)
                {
                    long before=Reads();
                    Tick();
                    // This counter covers outer blueprint cells or shared
                    // red inspections. It does not count in-memory columns.
                    long used=Reads()-before;
                    Require(used>=0 && used<=limit,"order respects its per-update inspection allowance");
                    peak=Math.Max(peak,used);
                    if (expectedBase!=null && GetOptional(order,"Frontier") is object current &&
                        !ReferenceEquals(current,page))
                    {
                        page=current;
                        var index=(byte[])Get(page,"baseTop");
                        Require(index.SequenceEqual(expectedBase),"one contiguous base height per projected column");
                    }
                    Require(!body.dead && !(bool)Get(order,"Recalling"),"order retains its own route");
                    observe();
                }
                Require(peak>0 && (expectedBase==null || page!=null),"the order actually selected work");
                long final=Reads();
                if (GetOptional(actor,"TaskWork")==null)
                {
                    Tick();
                    Require(Reads()==final,"finished order stops inspecting");
                }
                Console.WriteLine($"ORDER {name} peak={peak}/{limit} ticks={ticks} state={Get(job,"State")} gaps={Get(order,"Gaps")} feet={body.Bottom/16f}");
                return (string)Get(job,"State")=="succeeded" && GetOptional(actor,"TaskWork")==null &&
                    GetOptional(actor,"TaskTravel")==null && GetOptional(actor,"TaskWorldHand")==null && following();
            }

            // The near ceiling takes away jumping room. Mirror the whole
            // structure, including the starting point and the access side.
            bool Build(bool mirror)
            {
                const int width=10,top=floor-8;
                int X(int v)=>mirror ? width-1-v : v;
                Begin(left+(mirror ? width-5.375f : 5.375f),floor);
                var cells=new List<CaptureCell>();
                for(int x=0;x<width;x++)
                for(int y=0;y<8;y++)
                    if(x<5 || y<4)
                        cells.Add(new CaptureCell{X=X(x),Y=y,Layers=CaptureLayer.Tile,
                            TileType=(ushort)(x>=4 && y==3 || x==4 && y>3 ? TileID.WoodBlock : TileID.Stone)});
                    else if(y>=6 || x==5 || x==width-1)
                        cells.Add(new CaptureCell{X=X(x),Y=y,Layers=CaptureLayer.Wall,WallType=WallID.Wood});
                body.inventory[1].SetDefaults(ItemID.StoneBlock);
                body.inventory[1].stack=cells.Count(c=>c.TileType==TileID.Stone);
                body.inventory[2].SetDefaults(ItemID.WoodWall);
                body.inventory[2].stack=cells.Count(c=>c.Layers==CaptureLayer.Wall);
                body.inventory[3].SetDefaults(ItemID.Wood);
                body.inventory[3].stack=cells.Count(c=>c.TileType==TileID.WoodBlock);
                Place(context,host,input,Asset(host,cells.ToArray()),left,top);
                var expectedBase=new byte[width];
                for(int x=5;x<width;x++) expectedBase[X(x)]=floor-top;
                bool ok=Run("eave mirror="+mirror,()=>{},expectedBase);
                int matches=cells.Count(c=>c.Layers==CaptureLayer.Wall ? Main.tile[left+c.X,top+c.Y].wall==c.WallType :
                    Main.tile[left+c.X,top+c.Y].active() && Main.tile[left+c.X,top+c.Y].type==c.TileType);
                Console.WriteLine($"EAVE mirror={mirror} matching={matches}/{cells.Count}");
                Require(ok,"single order finishes the entire overhang");
                return matches==cells.Count && Scene(host).Length==0;
            }

            // The exposed deck is the only means of servicing the whole
            // upper run. A held mining swing must not sever it on either side.
            bool Remove()
            {
                const int width=45, roof=floor-23, deck=roof+8;
                Begin(left+width*.5f,deck);
                for(int x=left;x<left+width;x++)
                {
                    NativeToolsChecks.Tile(x,roof,TileID.WoodBlock);
                    NativeToolsChecks.Tile(x,deck,TileID.Platforms);
                }
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,roof,200,160);
                Call(host,"AcceptRedPointer",false,true,left+width-1,floor-1,200,160);
                Call(host,"CommitRed");
                int Remaining(int row)=>Enumerable.Range(left,width).Count(x=>Main.tile[x,row].active());
                int lost=-1;
                bool ok=Run("walkway",()=>{
                    if(lost<0 && body.Bottom.Y>(deck+2)*16) lost=Remaining(roof);
                });
                Console.WriteLine($"WALKWAY afterDrop={lost} roof={Remaining(roof)} deck={Remaining(deck)}");
                return ok && lost==0 && Remaining(roof)==0 && Remaining(deck)==0 && map.At(left,roof)==null;
            }
            // The isolated first block is in reach across a gap. The swing
            // starts without a walking approach, then meets the worker's
            // own support. Cutting past it would strand the far end.
            // A second run adds one lower block reachable from the start,
            // beyond the tool's reach once the worker crosses the deck.
            bool ReturnRun(bool lower)
            {
                const int width=45, roof=floor-23;
                Begin(left+7.5f,roof);
                for(int x=left;x<left+width;x++)
                    if(x!=left+1) NativeToolsChecks.Tile(x,roof,TileID.WoodBlock);
                if(lower) NativeToolsChecks.Tile(left+2,roof+4,TileID.WoodBlock);
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,roof,200,160);
                Call(host,"AcceptRedPointer",false,true,left+width-1,floor-1,200,160);
                Call(host,"CommitRed");
                int lost=-1;
                bool cleared=!lower;
                int Remaining()=>Enumerable.Range(left,width).Count(x=>Main.tile[x,roof].active());
                bool ok=Run("return run lower="+lower,()=>{
                    if(!cleared && !Main.tile[left+2,roof+4].active()) cleared=Remaining()>0;
                    if(lost<0 && body.Bottom.Y>(roof+2)*16) lost=Remaining();
                });
                Console.WriteLine($"RETURN RUN lost={lost} remaining={Remaining()} cleared={cleared}");
                return ok && cleared && lost==0 && Remaining()==0 && map.At(left,roof)==null;
            }
            // Once removed, the lower block cannot be replaced: no spare
            // material, wings, hook or second jump. Only the original hand
            // and actual landing can establish that the roof was reachable.
            void JumpFromLedge(int step,int height,int tool,int shift=0,bool platform=false,bool shaft=false)
            {
                const int x=left+1;
                int ledge=floor-step,roof=floor-height;
                Begin(x+.5f,floor);
                body.inventory[0].SetDefaults(tool);
                NativeToolsChecks.Tile(x,ledge,platform ? TileID.Platforms : TileID.WoodBlock);
                NativeToolsChecks.Tile(x+shift,roof,TileID.WoodBlock);
                if (shaft)
                    for (int y=roof;y<floor;y++)
                    {
                        NativeToolsChecks.Tile(x-2,y,TileID.Stone);
                        NativeToolsChecks.Tile(x+2,y,TileID.Stone);
                    }
                // Refresh native gravity and jump after moving this fixture
                // out of the previous scene. No inputs are forced in the job.
                Tick();
                Require(body.Bottom==new Vector2((x+.5f)*16,floor*16) && body.velocity==Vector2.Zero,
                    "start grounded below the intact ledge");
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,x+Math.Min(0,shift),roof,200,160);
                Call(host,"AcceptRedPointer",false,true,x+Math.Max(0,shift),floor-1,200,160);
                Call(host,"CommitRed");
                int time=0,stood=-1,upper=-1,lower=-1;
                bool ok=Run($"ledge {step}/{height} tool={tool} shift={shift} platform={platform} shaft={shaft}",()=>{
                    time++;
                    if (stood<0 && body.Bottom.Y==ledge*16 && body.velocity.Y==0 && Main.tile[x,ledge].active()) stood=time;
                    if (upper<0 && !Main.tile[x+shift,roof].active()) upper=time;
                    if (lower<0 && !Main.tile[x,ledge].active()) lower=time;
                });
                Console.WriteLine($"LEDGE stood={stood} upper={upper} lower={lower}");
                Require(ok && upper>0 && lower>0 && map.At(x,roof)==null && body.Bottom.Y==floor*16 &&
                    (shaft ? lower<upper && Enumerable.Range(roof,height).All(y=>Main.tile[x-2,y].active() &&
                        Main.tile[x+2,y].active()) : stood>0 && stood<upper && upper<lower),
                    "use the ledge before removing it, or open the shaft without touching its sides");
            }

            // Separate the two high runs so the first real cut identifies
            // the chosen edge. On the left an empty first row reverses the
            // old fixed scan without changing any of the actual work.
            void OutsideEdge(bool right)
            {
                const int width=33,roof=floor-17;
                Begin(left+(right ? width+2.5f : -3.25f),floor);
                body.armor[3].SetDefaults(ItemID.LongRainbowTrailWings);
                for(int i=0;i<width;i++)
                    if (i<4 || i>=width-4) NativeToolsChecks.Tile(left+i,roof,TileID.WoodBlock);
                Tick();
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,right ? roof : roof-1,200,160);
                Call(host,"AcceptRedPointer",false,true,left+width-1,floor-1,200,160);
                Call(host,"CommitRed");
                int first=-1;
                bool ok=Run("outside edge right="+right,()=>{
                    if(first>=0) return;
                    for(int i=0;i<width;i++)
                        if((i<4 || i>=width-4) && !Main.tile[left+i,roof].active()) { first=i; break; }
                });
                Require(ok && first==(right ? width-1 : 0) && map.At(left,roof)==null &&
                    Enumerable.Range(left,width).All(x=>!Main.tile[x,roof].active()) && body.Bottom.Y==floor*16,
                    "start at the reachable end of the first occupied row, clear both ends and land");
            }

            // The outer wall enters reach after its neighbour. Finish that
            // edge before moving away on the requested row. With an upper
            // target the same four walls only extend an existing swing.
            void MovingWall(bool mirror,bool extension=false)
            {
                const int row=floor-2;
                int x=left+(mirror ? 22 : 0), dir=mirror ? -1 : 1;
                Begin(x+.5f+dir*10.5f,floor);
                body.inventory[0].SetDefaults(ItemID.LunarHamaxeSolar);
                for(int i=0;i<4;i++) Main.tile[x+dir*i,row].wall=WallID.Wood;
                if(extension) Main.tile[x+dir,row-2].wall=WallID.Wood;
                body.velocity.X=-dir*3f;
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,row-(mirror ? 1 : 0)-(extension ? 2 : 0),200,160);
                Call(host,"AcceptRedPointer",false,true,left+22,floor-1,200,160);
                Call(host,"CommitRed");
                int[] cuts=new int[4];
                int time=0;
                bool ok=Run($"wall mirror={mirror} extension={extension}",()=>{
                    time++;
                    for(int i=0;i<4;i++) if(cuts[i]==0 && Main.tile[x+dir*i,row].wall==0) cuts[i]=time;
                });
                Require(ok && map.At(x,row)==null && cuts.All(t=>t>0) && cuts[1]<cuts[0] &&
                    (extension ? cuts[3]<cuts[0] : cuts[0]<cuts[3]),
                    "recover the approaching wall edge only on the requested row");
            }

            // The first strike exposes dirt. Check actual movement on
            // each edit and time beyond the native reuse interval. A
            // series of stationary runs could also finish the whole row.
            void WalkingPick(int tool,bool mirror)
            {
                const int width=68;
                int side=mirror ? -1 : 1;
                int X(int n)=>left+(mirror ? width-1-n : n);
                Begin(X(0)+.5f-side*1.25f,floor);
                owner.Bottom=new Vector2((X(0)+.5f-side*2.5f)*16,floor*16);
                body.inventory[0].SetDefaults(tool);
                for (int i=0;i<width;i++) NativeToolsChecks.Tile(X(i),floor,TileID.Grass);
                Tick();
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,floor-(mirror ? 1 : 0),200,160);
                Call(host,"AcceptRedPointer",false,true,left+width-1,floor,200,160);
                Call(host,"CommitRed");
                int time=0,last=0,missed=0,moving=0,changes=0;
                int interval=Math.Max(1,(int)(body.inventory[0].useTime*body.pickSpeed));
                bool ok=Run($"walking pick {tool} mirror={mirror}",()=>{
                    time++;
                    if (changes>=width*2) return;
                    int i=changes/2;
                    var tile=Main.tile[X(i),floor];
                    bool strip=(changes&1)==0;
                    if (strip ? tile.active() && tile.type==TileID.Grass : tile.active()) return;
                    Require(strip ? tile.active() && tile.type==TileID.Dirt : !tile.active(),
                        "strip and remove the same cell before advancing");
                    changes++;
                    // Allow starting acceleration and the separate step
                    // clear of the very last support at either end.
                    if (i<8 || i>=width-8) return;
                    if (body.velocity.X*side>0) moving++;
                    if (last>0) missed+=Math.Max(0,time-last-interval);
                    last=time;
                });
                Console.WriteLine($"WALKING PICK changes={changes} moving={moving} extra={missed} interval={interval}");
                Require(ok && changes==2*width && moving>=width/2 && missed<=width &&
                    map.At(left,floor)==null,"keep cutting on a continuous floor without crossing the work edge");
            }

            bool forward=Build(false), reverse=Build(true), removed=Remove();
            Require(forward && reverse && removed,"orders finish both working faces and dismantle their original deck");
            Require(ReturnRun(false),"a swing over a gap preserves the remaining deck until it is dismantled");
            Require(ReturnRun(true),"a protected deck still permits work on the exposed layer below it");
            JumpFromLedge(4,14,ItemID.IronPickaxe);
            JumpFromLedge(5,15,ItemID.IronPickaxe,shift:-1);
            JumpFromLedge(6,16,ItemID.IronPickaxe,shift:1);
            JumpFromLedge(4,14,ItemID.IronPickaxe,platform:true);
            JumpFromLedge(5,14,ItemID.CopperPickaxe);
            JumpFromLedge(4,12,ItemID.IronPickaxe,shaft:true);
            JumpFromLedge(4,14,ItemID.SolarFlarePickaxe,shaft:true);
            var wingStats=ArmorIDs.Wing.Sets.Stats;
            try
            {
                Terraria.Initializers.WingStatsInitializer.Load();
                OutsideEdge(true);
                OutsideEdge(false);
            }
            finally { ArmorIDs.Wing.Sets.Stats=wingStats; }
            MovingWall(false);
            MovingWall(true);
            MovingWall(false,extension:true);
            WalkingPick(ItemID.CopperPickaxe,false);
            WalkingPick(ItemID.TitaniumPickaxe,true);
            WalkingPick(ItemID.SolarFlarePickaxe,false);
            WalkingPick(ItemID.PickaxeAxe,false);
        }
    }
}
