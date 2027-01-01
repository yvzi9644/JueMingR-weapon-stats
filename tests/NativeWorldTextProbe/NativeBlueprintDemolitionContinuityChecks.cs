using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void DemolitionContinuity(object context,object host,object tools,object input)
        {
            var map=(RedRegionMap)Get(host,"redMap");
            var use=Get(tools,"Use");
            void Mark(int x,int y,int right,int bottom)
            {
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,x,y,200,160);
                Call(host,"AcceptRedPointer",false,true,right,bottom,200,160);
                Call(host,"CommitRed");
                Require(map.Regions.Count==1 && map.Regions[0].Area==(right-x+1)*(bottom-y+1),"confirmed demolition test area");
                Call(host,"SetAutoDemolish",true);
            }
            void Stop()
            {
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                Call(host,"SetAutoDemolish",false);
                Call(host,"SetRemoveConflicts",false);
                SetAutomatic(host,input,false);
                if (map.Regions.Count!=0) Call(host,"RetireRedRegion",map.Regions[0]);
                Until(context,input,()=>!(bool)Get(use,"Active") && Main.LocalPlayer.selectedItem==0);
            }
            void Frame(int empty,int aim=56,bool manual=false)
            {
                var p=Main.LocalPlayer;
                NativeToolExecutionChecks.Sample(context,input,new Vector2(aim*16+8,41*16+8),manual);
                NativeQuickItemChecks.BeginWorldStep(); p.Update(0); Call(context,"UpdateRuntime"); constructionInputTail();
                if (empty==0) return;
                var prepared=GetOptional(host,"preparedRemoval");
                long reads=(long)Get(host,"DemolitionSearchReads");
                int time=p.itemTime,animation=p.itemAnimation;
                NativeToolExecutionChecks.Outer(context,input,empty);
                Require(ReferenceEquals(prepared,GetOptional(host,"preparedRemoval")) && p.itemTime==time &&
                    p.itemAnimation==animation && (long)Get(host,"DemolitionSearchReads")==reads,
                    "an unsampled outer update preserves removal, performs no search and advances no timer");
            }

            // Start walking away from the right edge with a real movement
            // input and initial velocity. Tile 80 is still in range for the
            // first cooldown sample but not by the next strike. The original
            // cursor and the automatic lease must both follow the turn.
            bool mouse=Main.SmartCursorWanted_Mouse,pad=Main.SmartCursorWanted_GamePad;
            try
            {
                foreach (bool automatic in new[] { false,true })
                {
                    var p=Reset(context,host,tools,input);
                    p.inventory[0].SetDefaults(automatic ? ItemID.Gel : ItemID.ShroomiteDiggingClaw);
                    if (automatic) p.inventory[12].SetDefaults(ItemID.ShroomiteDiggingClaw);
                    Main.SmartCursorWanted_Mouse=true;
                    Main.SmartCursorWanted_GamePad=false;
                    Main.screenPosition.X=75*16-400;
                    p.position.X=75*16+3;
                    p.velocity.X=-3;
                    foreach (int x in new[] {72,77,80}) NativeToolsChecks.Tile(x,41,TileID.Dirt);
                    if (automatic) Mark(72,41,80,41);
                    long maxReads=0;
                    for (int frame=0;frame<=4;frame++)
                    {
                        var aim=new Vector2((frame<3 ? 90 : 56)*16+8,41*16+8);
                        NativeToolExecutionChecks.Sample(context,input,aim,!automatic,-1);
                        long reads=(long)Get(host,"DemolitionSearchReads");
                        NativeQuickItemChecks.BeginWorldStep(); p.Update(0); Call(context,"UpdateRuntime"); constructionInputTail();
                        if (automatic) NativeToolExecutionChecks.Outer(context,input,1+frame%2);
                        maxReads=Math.Max(maxReads,(long)Get(host,"DemolitionSearchReads")-reads);
                        bool edge=p.IsInTileInteractionRange(80,41,TileReachCheckSettings.Simple,
                            p.inventory[automatic ? 12 : 0].tileBoost);
                        Require(!Main.tile[77,41].active() && Main.tile[80,41].active() && (frame!=0 || edge) &&
                            (frame!=3 || !edge) && Main.tile[72,41].active()==(frame<4),
                            $"moving smart cursor hit at 0@77 then 4@72 auto={automatic} frame={frame} pos={p.position} edge={edge} target={Player.tileTargetX} " +
                            $"tiles={Main.tile[72,41].active()}/{Main.tile[77,41].active()}/{Main.tile[80,41].active()} held={p.HeldItem.type} " +
                            $"animation={p.itemAnimation} time={p.itemTime} use={Get(use,"Active")} slot={p.selectedItem} reads={maxReads}");
                    }
                    Require(maxReads<=9,"each world step visits the nine-cell span at most once across all hooks, reads="+maxReads);
                    Console.WriteLine($"Red walking auto={automatic} hits=0@77,4@72 edge=80 retained maxReads={maxReads}");
                    if (automatic) Stop();
                    // Retire the real manual press and held animation before
                    // replacing its inventory with the automatic comparison.
                    else for (int i=0;i<40;i++) Step(context,input);
                }
            }
            finally
            {
                Main.SmartCursorWanted_Mouse=mouse;
                Main.SmartCursorWanted_GamePad=pad;
            }

            // A shorter, faster pick and a long hamaxe must not alternate
            // with each other or pound a blocked wall on the far edge.
            foreach (bool empty in new[] { false,true })
            {
                var p=Reset(context,host,tools,input);
                p.inventory[0].SetDefaults(ItemID.Gel);
                p.inventory[12].SetDefaults(ItemID.ShroomiteDiggingClaw);
                p.inventory[13].SetDefaults(ItemID.LunarHamaxeStardust);
                for (int x=42;x<=44;x++)
                {
                    NativeToolsChecks.Tile(x,41,TileID.Dirt);
                    Main.tile[x,41].wall=WallID.Wood;
                }
                NativeToolsChecks.Tile(47,41,TileID.Mud);
                Main.tile[47,41].wall=Main.tile[48,41].wall=WallID.Wood;
                Require(!p.IsInTileInteractionRange(47,41,TileReachCheckSettings.Simple,p.inventory[12].tileBoost) &&
                    p.IsInTileInteractionRange(48,41,TileReachCheckSettings.Simple,p.inventory[13].tileBoost),
                    "far solid is outside the claw; long hammer alone could reach the far wall");
                Mark(42,41,48,41);
                var picks=new List<int>(); var walls=new List<int>();
                long sorts=(long)Get(host,"DemolitionFallbackSorts");
                int borrowed=0;
                for (int frame=0;frame<150;frame++)
                {
                    Frame(empty ? 1+frame%2 : 0);
                    if ((bool)Get(use,"Demolishing")) borrowed++;
                    int blocks=0,cleared=0;
                    for (int x=42;x<=44;x++)
                    {
                        if (!Main.tile[x,41].active()) blocks++;
                        if (Main.tile[x,41].wall==0) cleared++;
                    }
                    if (blocks>picks.Count) picks.Add(frame);
                    if (cleared>walls.Count) walls.Add(frame);
                    Require((cleared==0 || blocks==3) && Main.tile[47,41].active() && Main.tile[47,41].wall==WallID.Wood &&
                        Main.tile[47,41].slope()==0 && !Main.tile[47,41].halfBrick() && Main.tile[48,41].wall==WallID.Wood,
                        "all near bodies first, no far hammer-through or continuation beyond shared reach");
                }
                Console.WriteLine($"Red mixed empty={empty} picks={string.Join(",",picks)} walls={string.Join(",",walls)} far=retained fallbackSorts={(long)Get(host,"DemolitionFallbackSorts")-sorts}");
                Require(borrowed>0 && picks.Count==3 && walls.Count==3 && picks[1]-picks[0]==4 && picks[2]-picks[1]==4 &&
                    walls[1]-walls[0]==3 && walls[2]-walls[1]==3 && (long)Get(host,"DemolitionFallbackSorts")==sorts &&
                    !(bool)Get(use,"Active") && p.selectedItem==0 && map.Regions.Count==1,
                    $"short pick and long hammer retain every same-tool opportunity: picks={string.Join(",",picks)} walls={string.Join(",",walls)}");
                p.position.X+=3*16;
                Until(context,input,()=>map.Regions.Count==0);
                Require(!Main.tile[47,41].active() && Main.tile[47,41].wall==0 && Main.tile[48,41].wall==0,
                    "walking closer unlocks the actual short tool");
                Stop();
            }

            var player=Reset(context,host,tools,input);
            player.inventory[0].SetDefaults(ItemID.Gel);
            player.inventory[12].SetDefaults(ItemID.ShroomiteDiggingClaw);
            player.inventory[13].SetDefaults(ItemID.LunarHamaxeSolar);
            NativeToolsChecks.Tile(47,41,TileID.Mud);
            Main.tile[48,41].wall=Main.tile[48,39].wall=WallID.Wood;
            Mark(47,41,48,41);
            NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
            Call(host,"ToggleRed");
            Call(host,"AcceptRedPointer",true,false,48,39,200,160);
            Call(host,"AcceptRedPointer",false,true,48,39,200,160);
            Call(host,"CommitRed");
            Require(map.Regions.Count==2,"independent wall has its own region");
            Until(context,input,()=>Main.tile[48,39].wall==0 && map.Regions.Count==1 && !(bool)Get(use,"Active"));
            Require(Main.tile[48,41].wall==WallID.Wood,"a separate wall-only job uses full hammer reach");
            player.inventory[12].TurnToAir();
            Until(context,input,()=>Main.tile[48,41].wall==0);
            Require(Main.tile[47,41].active(),"a missing pick no longer clips the separate legal wall within this region");
            Stop();

            player=Reset(context,host,tools,input);
            player.inventory[12].SetDefaults(ItemID.LunarHamaxeSolar);
            for (int x=41;x<=45;x++) for (int y=39;y<=43;y++) Main.tile[x,y].wall=WallID.DirtUnsafe;
            Mark(42,40,44,42);
            long start=(long)Get(host,"DemolitionSearchReads");
            for (int i=0;i<36;i++)
            {
                Frame(2);
                Require(!(bool)Get(use,"Active") && Main.tile[42,41].wall==WallID.DirtUnsafe &&
                    Main.tile[41,41].wall==WallID.DirtUnsafe,"sealed natural walls never borrow a hammer or reach outside");
            }
            long scans=(long)Get(host,"DemolitionSearchReads")-start;
            Require(scans>0 && scans<=9*13,"sealed search sleeps between complete passes over just the nine marked cells, reads="+scans);
            WorldGen.KillWall(41,41);
            Until(context,input,()=>map.Regions.Count==0);
            Require(Main.tile[41,40].wall==WallID.DirtUnsafe && Main.tile[44,42].wall==0,
                "a legal adjacent opening allows inward work only");
            Stop();

            player=Reset(context,host,tools,input);
            for (int x=42;x<=44;x++) NativeToolsChecks.Tile(x,41,TileID.Stone);
            Mark(42,41,44,41);
            int damaged=-1;
            for (int i=0;i<60 && damaged<0;i++)
            {
                Frame(1);
                for (int x=42;x<=44;x++)
                {
                    int slot=player.hitTile.TryFinding(x,41,1);
                    if (slot>=0 && player.hitTile.data[slot].damage>0) damaged=x;
                }
            }
            Require(damaged>=0 && Main.tile[damaged,41].active(),"weak pick applied real partial damage");
            for (int i=0;i<100 && Main.tile[damaged,41].active();i++) Frame(2,25);
            Require(!Main.tile[damaged,41].active(),"changing direction cannot rotate away from a partial blow");
            for (int i=0;i<36;i++) Frame(0,25,true);
            for (int x=42;x<=44;x++) if (x!=damaged) Require(Main.tile[x,41].active(),"real manual takeover stops the next automatic blow");
            Stop();

            player=Reset(context,host,tools,input);
            player.inventory[12].SetDefaults(ItemID.ShroomiteDiggingClaw);
            player.inventory[13].SetDefaults(ItemID.SolarFlarePickaxe);
            var cells=new CaptureCell[3];
            for (int i=0;i<3;i++)
            {
                NativeToolsChecks.Tile(42+i,41,TileID.Dirt);
                cells[i]=new CaptureCell { X=i,Layers=CaptureLayer.Tile,TileType=TileID.Stone };
            }
            NativeToolsChecks.Tile(45,41,TileID.Dirt);
            Place(context,host,input,Asset(host,cells),42,41);
            Call(host,"SetRemoveConflicts",true); SetAutomatic(host,input,true);
            int hits=0, last=-1;
            for (int i=0;i<180 && hits<3;i++)
            {
                Frame(1+i%2);
                int count=0;
                for (int x=42;x<=44;x++) if (!Main.tile[x,41].active()) count++;
                if (count==hits) continue;
                Require(count==hits+1 && player.HeldItem.type==ItemID.ShroomiteDiggingClaw && (last<0 || i-last==4),
                    "blue obstructions also prefer the faster sufficient tool without losing same-animation hits");
                last=i; hits=count;
            }
            Require(hits==3 && Main.tile[45,41].active() && Scene(host).Length==1,"blue scope and missing rebuild material stay independent");
            Stop();
        }
    }
}
