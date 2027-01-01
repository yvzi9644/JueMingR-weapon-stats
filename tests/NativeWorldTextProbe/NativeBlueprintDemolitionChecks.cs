using System;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // This disposable world has an actual owner/world key. Use the
        // normal selection, ItemCheck and world-change reader throughout.
        private static void ConstructionDemolition(object context, object host, object tools, object input)
        {
            var p=Reset(context,host,tools,input);
            var map=(RedRegionMap)Get(host,"redMap");
            try
            {
                Until(context,input,()=> (bool)Get(host,"RedSceneReady"));
                Require(!(bool)Get(host,"AutoDemolishEnabled") && !(bool)Get(host,"RemoveConflictsEnabled"),
                    "both new switches default off");
                long idle=(long)Get(host,"RedVerificationReads"),search=(long)Get(host,"DemolitionSearchReads");
                for (int i=0;i<12;i++) Step(context,input);
                Require((long)Get(host,"RedVerificationReads")==idle && (long)Get(host,"DemolitionSearchReads")==search,
                    "empty scene has no clearance or tool search");
                p.inventory[12].SetDefaults(ItemID.PlatinumPickaxe);
                p.inventory[0].SetDefaults(ItemID.Gel);
                NativeToolsChecks.Tile(43,42,TileID.Dirt);
                NativeToolsChecks.Tile(44,42,TileID.Stone);
                Main.tile[44,42].wall=WallID.Wood;
                Main.tile[44,42].wire(true); Main.tile[44,42].wire4(true); Main.tile[44,42].actuator(true);
                Main.tile[43,42].liquid=16;
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,43,42,200,160);
                Call(host,"AcceptRedPointer",false,true,44,42,200,160);
                Call(host,"CommitRed");
                Require(map.Regions.Count==1 && map.Regions[0].Area==2,"confirmed real red span");
                var region=map.Regions[0];
                for(int i=0;i<30;i++)Step(context,input);
                Require(Main.tile[43,42].active() && Main.tile[44,42].active() &&
                    (long)Get(host,"DemolitionSearchReads")==search && (long)Get(host,"RedVerificationReads")-idle==2,
                    "an idle nonempty red component verifies once, without choosing a tool, reads="+
                    ((long)Get(host,"RedVerificationReads")-idle)+" search="+((long)Get(host,"DemolitionSearchReads")-search)+
                    " active="+Main.tile[43,42].active()+"/"+Main.tile[44,42].active()+" ready="+Get(host,"RedSceneReady"));
                Call(host,"SetAutoDemolish",true);
                Until(context,input,()=> !Main.tile[43,42].active() && !Main.tile[44,42].active());
                Require(map.Current(region) && Main.tile[44,42].wall==WallID.Wood && Main.tile[44,42].actuator() &&
                    Main.tile[44,42].wire() && Main.tile[44,42].wire4(),"missing tools retain the same component");
                Require(WorldGen.PlaceTile(43,42,TileID.Sand,true,true),"new sand in a previously empty red cell");
                p.inventory[13].SetDefaults(ItemID.WireCutter); p.inventory[14].SetDefaults(ItemID.WoodenHammer);
                // Native timers count real Update steps. Sleeping between
                // hits would measure Windows timer granularity instead.
                int steps=0;
                while (steps<900 && (map.Regions.Count!=0 || (bool)Get(Get(tools,"Use"),"Active") || p.selectedItem!=0))
                { Step(context,input); steps++; }
                var t=Main.tile[44,42];
                Require(map.Regions.Count==0 && !(bool)Get(Get(tools,"Use"),"Active") && p.selectedItem==0,
                    $"red retirement after {steps} updates: wall={t.wall} actuator={t.actuator()} wire={t.wire()}/{t.wire4()} reads={Get(host,"RedVerificationReads")} regions={map.Regions.Count}");
                Require(!(bool)Get(host,"AutoBuildEnabled") && !Main.tile[43,42].active() && Main.tile[44,42].wall==0 &&
                    !Main.tile[44,42].actuator() && !Main.tile[44,42].wire4() && !Main.tile[44,42].wire() &&
                    (bool)Call(host,"RedCompleted",region) && p.inventory[0].type==ItemID.Gel,
                    "ordinary native tools cleared all non-liquid layers, retired the region and returned selection");
                Require(WorldGen.PlaceTile(43,42,TileID.Stone,true,true),"rebuild after red retirement");
                for (int i=0;i<90;i++) Step(context,input);
                Require(Main.tile[43,42].active(),"retired component cannot attack a new building");
                Call(host,"SetAutoDemolish",false);
                p=Reset(context,host,tools,input);
                Require(WorldGen.PlaceObject(44,42,TileID.Chairs,true),"original chair has a real two-member footprint");
                var cover=new CaptureCell { Layers=CaptureLayer.Wall,WallType=WallID.Wood };
                Place(context,host,input,Asset(host,cover),44,41);
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,44,42,200,160);
                Call(host,"AcceptRedPointer",false,true,44,42,200,160);
                Call(host,"CommitRed");
                Require(map.At(44,42)!=null && map.At(44,41)==null,"red spans only touch the lower member");
                Call(host,"SetAutoDemolish",true);
                for (int i=0;i<100;i++) Step(context,input);
                Require(Main.tile[44,41].active() && Main.tile[44,42].active() && map.Regions.Count==1,
                    "a blue box touching the opposite member protects the whole chair");
                Call(host,"ClearProjection");
                Until(context,input,()=>map.Regions.Count==0 && !(bool)Get(Get(tools,"Use"),"Active"));
                Require(!Main.tile[44,41].active() && !Main.tile[44,42].active() && Main.tile[44,43].active(),
                    "ordinary partial overlap can remove the whole item without clearing other cells");
                Call(host,"SetAutoDemolish",false);
                p=Reset(context,host,tools,input);
                NativeToolsChecks.Tile(44,42,TileID.Dirt);
                var cell=new CaptureCell { Layers=CaptureLayer.Tile,TileType=TileID.Stone };
                Place(context,host,input,Asset(host,cell),44,42); SetAutomatic(host,input,true);
                for (int i=0;i<90;i++) Step(context,input);
                Require(Main.tile[44,42].active() && Main.tile[44,42].type==TileID.Dirt,"closed replacement switch preserves conflict");
                Call(host,"SetRemoveConflicts",true);
                Until(context,input,()=>!Main.tile[44,42].active());
                Require(Scene(host).Length==1,"without stone only the real obstruction is gone");
                p.inventory[12].SetDefaults(ItemID.StoneBlock); p.inventory[12].stack=3;
                Until(context,input,()=>Scene(host).Length==0);
                Require(Main.tile[44,42].active() && Main.tile[44,42].type==TileID.Stone && p.inventory[12].stack==2,
                    "resupply follows a fresh read and one real debit");
                NativeToolsChecks.Tile(45,42,TileID.Stone);
                cell.TilePaint=1; Place(context,host,input,Asset(host,cell),45,42);
                for (int i=0;i<100;i++) Step(context,input);
                Require(Scene(host).Length==1 && Main.tile[45,42].active() && p.inventory[12].stack==2,
                    "missing paint leaves the body intact and the projection incomplete");
                ConstructionDoorObstruction(context,host,tools,input);
                DemolitionContinuity(context,host,tools,input);
                ConstructionDelayedRebuild(context,host,tools,input);
            }
            finally
            {
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                Call(host,"SetAutoDemolish",false); Call(host,"SetRemoveConflicts",false);
                Call(host,"SetAutoBuild",false); Call(host,"ClearProjection");
            }
        }

        private static void ConstructionDoorObstruction(object context, object host, object tools, object input)
        {
            var p = Reset(context, host, tools, input);
            p.position.X = 42 * 16;
            var entry = DoorRepairCapture(context, host, input, -1, 1, 1);
            DoorRepairPlace(45, 0);
            WorldGen.PlaceWall(44, 40, WallID.Wood);
            Require(WorldGen.PlaceTile(44, 40, TileID.Dirt, true, true), "a real block stands in the unused wing of a closed door");
            Place(context, host, input, entry, 44, 40);
            p.inventory[12].SetDefaults(ItemID.WoodenHammer);
            Call(host,"SetRemoveConflicts",true);
            SetAutomatic(host,input,true);
            Until(context,input,()=>Main.tile[44,40].wall==0 && !(bool)Get(Get(tools,"Use"),"Active"));
            for (int i=0;i<120;i++) Step(context,input);
            Require(Main.tile[44,40].active() && Main.tile[44,40].type==TileID.Dirt && Main.tile[45,40].active() && Main.tile[45,40].type==TileID.ClosedDoor,
                "the original wing keeps its unrelated foreground while the independent wrong wall can be removed");
            WorldGen.KillTile(45,41);
            Require(!Main.tile[45,40].active(), "the original door is now gone");
            Until(context,input,()=>!Main.tile[44,40].active());
            Require(Main.tile[44,40].wall==0, "without a matching hinge the same block obstructs the saved open door");
        }

        private static void ConstructionDelayedRebuild(object context, object host, object tools, object input)
        {
            Reset(context,host,tools,input);
            var client=Main.clientPlayer; var actor=Main.player[1];
            try
            {
                using(var wire=new NativeCompanionWorldReceiptChecks.NativeWire(0,1,new Microsoft.Xna.Framework.Rectangle(35,35,18,14)))
                {
                    Main.clientPlayer=new Player(); Main.player[1]=new Player {whoAmI=1,active=true};
                    Call(context,"UpdateRuntime");
                    var p=Reset(context,host,tools,input);
                    NativeToolsChecks.Tile(43,42,TileID.Dirt);
                    NativeToolsChecks.Tile(44,42,TileID.Dirt);
                    wire.Authority[44,42].active(true); wire.Authority[44,42].type=TileID.Dirt;
                    CaptureCell Stone(int dx) => new CaptureCell { X=dx,Layers=CaptureLayer.Tile,TileType=TileID.Stone };
                    var placement=Place(context,host,input,Asset(host,Stone(0),Stone(1),Stone(2)),43,42);
                    Call(host,"SetRemoveConflicts",true);
                    var args=new object[]{placement,Stone(1),Array.Empty<CaptureObject>(),(ushort)0,null};
                    Require((bool)Call(host,"TryBlueDemolition",args),"actor sees actual dirt obstruction");
                    var attempt=Guid.NewGuid();
                    var proof=Call(host,"BindDemolitionPrediction",args[4],attempt,Main.player[1]);
                    Require((bool)Call(host,"BeginTaskBuildNative",proof,attempt),"actor starts actual foreground removal");
                    WorldGen.KillTile(44,42);
                    Call(host,"EndTaskBuildNative",proof);
                    ushort Pending(int x) => (ushort)Call(host,"PendingTaskBuildLayers",x,42);
                    Require(Pending(44)==1 && !Main.tile[44,42].active(),"actor's predicted removal is awaiting a server image");
                    SetAutomatic(host,input,true);
                    Until(context,input,()=>Pending(43)==1 && !Main.tile[43,42].active());
                    Call(host,"SetRemoveConflicts",false);
                    p.inventory[12].SetDefaults(ItemID.StoneBlock);p.inventory[12].stack=5;
                    Until(context,input,()=>Main.tile[45,42].active());
                    for(int i=0;i<120;i++) Step(context,input);
                    Require(!Main.tile[43,42].active() && !Main.tile[44,42].active() && Pending(43)==1 && Pending(44)==1 &&
                        Main.tile[45,42].type==TileID.Stone && p.inventory[12].stack==4,
                        "only the adjacent point can consume stone while both predicted removals are open");
                    wire.DecodePrimary(wire.ServerSquare(44,42));
                    wire.DecodePrimary(wire.ServerSquare(43,42));
                    Until(context,input,()=>Main.tile[43,42].active());
                    for(int i=0;i<60;i++) Step(context,input);
                    Require(Pending(43)==0 && Pending(44)==0 && Main.tile[44,42].active() && Main.tile[44,42].type==TileID.Dirt &&
                        Main.tile[43,42].type==TileID.Stone && p.inventory[12].stack==3,
                        "confirmed empty receives exactly one stone and the rejected removal keeps the restored dirt");
                    Call(host,"SetAutoBuild",false); Call(host,"ClearProjection");
                    ConstructionDelayedFill(context,host,tools,input,wire);
                    ConstructionRelaySupport(context,host,tools,input,wire);
                }
            }
            finally
            {
                Main.clientPlayer=client; Main.player[1]=actor; Call(context,"UpdateRuntime");
            }
        }

        // A native 17 relay is not a section image. Keep the original
        // recipient's debt, but test attachment against the live neighbour.
        private static void ConstructionRelaySupport(object context,object host,object tools,object input,
            NativeCompanionWorldReceiptChecks.NativeWire wire)
        {
            wire.ResetTiles();
            Reset(context,host,tools,input);
            const int x=45, y=42;
            var stone=new Item(ItemID.StoneBlock);
            var placement=Place(context,host,input,Asset(host,
                new CaptureCell { Layers=CaptureLayer.Tile,TileType=TileID.Stone },
                new CaptureCell { Y=1,Layers=CaptureLayer.Tile,TileType=TileID.Stone }),x,y-1);
            object Proof(int row,Guid attempt)
            {
                var point=new BlueprintProjectionBounds(x,row,1,1);
                return Call(host,"BindTaskBuildPrediction",placement,Get(placement,"View"),point,point.Expand(1),(ushort)1,attempt);
            }
            bool Attached() => (bool)Call(host,"CompanionAttachment",x,y-1,stone,false);
            var id=Guid.NewGuid();
            var lower=Proof(y,id);
            Require(!Attached() && (bool)Call(host,"BeginTaskBuildNative",lower,id),"no support before placement");
            Require(WorldGen.PlaceTile(x,y,TileID.Stone),"real local support");
            Call(host,"EndTaskBuildNative",lower);
            var request=wire.Serialize(()=>NetMessage.SendData(17,number:1,number2:x,number3:y,number4:TileID.Stone));
            var frames=wire.ServerReceive(wire.Authority,wire.Actor,request,wire.Primary);
            Require(frames.Length==1 && frames[0][2]==17 && wire.Authority[x,y].active(),"authority placed and relayed only 17");
            wire.DecodePrimary(frames[0]);
            var retry=Guid.NewGuid();
            Require((ushort)Call(host,"PendingTaskBuildLayers",x,y)==1 && !(bool)Call(host,"BeginTaskBuildNative",Proof(y,retry),retry),
                "weak relay does not authorize replay of the same block");
            Require(Attached() && !(bool)Call(host,"TaskBuildPlacementPending",Proof(y-1,Guid.NewGuid())),
                "an adjoining fresh target can use the visible support without settling it");
            wire.Authority[x,y]=new Tile();
            wire.DecodePrimary(wire.ServerSquare(x,y));
            Require(!Main.tile[x,y].active() && !Attached(),"correction removes attachment immediately");
            Call(host,"ClearProjection");
            Console.WriteLine("PASS pending block17 prevents duplicate submission, supports an adjacent target and loses support on tile20");
        }

        private static void ConstructionDelayedFill(object context,object host,object tools,object input,
            NativeCompanionWorldReceiptChecks.NativeWire wire)
        {
            var p=Reset(context,host,tools,input);
            Main.tile[44,42].wall=WallID.Wood;
            Main.tile[44,41].wall=Main.tile[44,43].wall=Main.tile[45,42].wall=WallID.Stone;
            CaptureCell Wall(int dx) => new CaptureCell { X=dx,Layers=CaptureLayer.Wall,WallType=WallID.Stone };
            var placement=Place(context,host,input,Asset(host,Wall(0),Wall(1),Wall(3)),43,42);
            Call(host,"SetRemoveConflicts",true);
            var args=new object[]{placement,Wall(1),Array.Empty<CaptureObject>(),(ushort)0,null};
            Require((bool)Call(host,"TryBlueDemolition",args),"an actual mismatched wall can be removed");
            var attempt=Guid.NewGuid();
            var proof=Call(host,"BindDemolitionPrediction",args[4],attempt,Main.player[1]);
            Require((bool)Call(host,"BeginTaskBuildNative",proof,attempt),"an actor opens the wall prediction");
            WorldGen.KillWall(44,42);
            Call(host,"EndTaskBuildNative",proof);
            Require((ushort)Call(host,"PendingTaskBuildLayers",44,42)==2 && Main.tile[44,42].wall==0,
                "only the predicted empty wall is pending");
            var origin=new BlueprintProjectionBounds(43,42,1,1);
            var wall=Call(host,"BindTaskBuildPrediction",placement,Get(placement,"View"),origin,origin.Expand(1),(ushort)2,attempt);
            p.inventory[12].SetDefaults(ItemID.StoneWall);
            Set(wall,"WallSource",p.inventory[12]);
            Require(!(bool)Call(host,"TaskBuildPlacementPending",wall),"a single wall cannot trigger the extra fill");
            p.inventory[12].stack=6;
            Require((bool)Call(host,"TaskBuildPlacementPending",wall) && !(bool)Call(host,"BeginTaskBuildNative",wall,attempt),
                "even without zones the pending side hole prevents this companion wall start");
            Call(host,"SetRemoveConflicts",false); SetAutomatic(host,input,true);
            Until(context,input,()=>Main.tile[46,42].wall==WallID.Stone);
            for(int i=0;i<100;i++)Step(context,input);
            Require(Main.tile[43,42].wall==0 && Main.tile[44,42].wall==0 && p.inventory[12].stack==5,
                "the player spends one independent wall without filling the unconfirmed hole");
            wire.Authority[44,42]=new Tile();
            wire.DecodePrimary(wire.ServerSquare(44,42));
            Until(context,input,()=>Main.tile[43,42].wall==WallID.Stone && Main.tile[44,42].wall==WallID.Stone);
            Require(p.inventory[12].stack==3,"native wall work resumes with exactly two more walls after confirmation");
            Call(host,"SetAutoBuild",false); Call(host,"ClearProjection");
        }
    }
}
