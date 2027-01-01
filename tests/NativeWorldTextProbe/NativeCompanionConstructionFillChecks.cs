using System;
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
        // Translate the occupied trench into the middle of the isolated world.
        // No save, profile, blueprint identity or world coordinate is needed.
        private static void ConstructionFill(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following)
        {
            const int floor=86;
            // The CPU fixture skips the vanilla menu's movement data bootstrap.
            Terraria.Initializers.WingStatsInitializer.Load();
            NativeCombatLiveContextChecks.InitializeMount();
            ConstructionCadence(context,host,input,actor,owner,body,other,dispatch);
            ConstructionRuns(context,host,input,actor,owner,body,other,dispatch,following);
            var navigator=Get(Get(actor,"Behavior"),"Navigator");
            // '.' missing, '#' correct, '!' wrong support, space outside the plan.
            void Build(string label,string[] rows,float feet,bool equipped=false,bool occupied=false,bool unsupported=false,bool mirror=false,bool tunnel=false)
            {
                int width=rows[0].Length, height=rows.Length, top=floor-height;
                int left=Math.Min(65,146-width);
                Call(host,"ClearProjection");
                int WorldX(int x) => mirror ? left+width-1-x : left+x;
                for (int x=42;x<155;x++)
                for (int y=46;y<=floor+8;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y<floor && (tunnel ? x<left+4 && y>=top :
                        !((x==WorldX(width) || x==WorldX(width+1)) && y>=top-2))) continue;
                    bool grass=(y==floor && (x==WorldX(width-2) || x==WorldX(width-1))) ||
                        (y==floor+1 && x==WorldX(width-1)) || (y==top-2 && x==WorldX(width));
                    NativeToolsChecks.Tile(x,y,grass ? TileID.Grass : TileID.Dirt);
                    Main.tile[x,y].wall=WallID.DirtUnsafe;
                }
                var cells=(from y in Enumerable.Range(0,height) from x in Enumerable.Range(0,width)
                    where rows[y][x]!=' ' select new CaptureCell { X=x,Y=y,Layers=CaptureLayer.Tile,TileType=TileID.Dirt }).ToArray();
                bool replace=rows[0].Contains("!");
                var missing=cells.Where(c=>rows[c.Y][c.X]!='#').ToArray();
                foreach (var c in cells.Where(c=>rows[c.Y][c.X]=='#')) NativeToolsChecks.Tile(left+c.X,top+c.Y,TileID.Dirt);
                if (replace)
                {
                    Call(host,"SetRemoveConflicts",true);
                    NativeToolsChecks.Tile(left+missing.Single().X,top,TileID.Stone);
                    body.inventory[7].SetDefaults(ItemID.SolarFlarePickaxe);
                }
                bool Done(CaptureCell c) => Main.tile[left+c.X,top+c.Y].active() && Main.tile[left+c.X,top+c.Y].type==TileID.Dirt;
                foreach (var drop in Main.item) if (drop!=null && drop.type==ItemID.DirtBlock) drop.TurnToAir();
                foreach (var piece in body.inventory) if (piece.type==ItemID.DirtBlock) piece.TurnToAir();
                body.armor[3]=new Item(equipped ? ItemID.LongRainbowTrailWings : 0);
                body.armor[4]=new Item(equipped ? ItemID.TerrasparkBoots : 0);
                body.miscEquips[3]=new Item(equipped ? ItemID.WitchBroom : 0);
                body.miscEquips[4]=new Item(equipped ? ItemID.SpookyHook : 0);
                body.inventory[12].SetDefaults(ItemID.DirtBlock);
                body.inventory[12].stack=1000;
                owner.Bottom=new Vector2((mirror ? left+width+1.75f : left-1.75f)*16,floor*16);
                other.Bottom=new Vector2((mirror ? left+width+5 : left-5)*16,floor*16);
                var start=new Vector2((left+feet)*16,(replace ? top : floor)*16);
                body.Bottom=start;
                owner.velocity=body.velocity=other.velocity=Vector2.Zero;
                // Relocation between independent trials is not a fall.
                foreach (var player in new[]{owner,body,other}) player.fallStart=player.fallStart2=(int)(player.position.Y/16f);
                Place(context,host,input,Asset(host,cells),left,top);
                int blockedX=WorldX(width-1);
                var npc=Main.npc.First(n=>!n.active);
                if (occupied)
                {
                    npc.SetDefaults(NPCID.Bunny);
                    npc.Bottom=new Vector2(blockedX*16+8,floor*16);
                    npc.active=true;
                    Require(!Collision.EmptyTile(blockedX,floor-1),"bunny overlaps the far support");
                }
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                Require(body.Bottom==start && !(bool)Get(order,"Recalling"),label+" starts inside the site without recall");
                int uses=0, steps=0, movements=0, strikes=0;
                bool traveled=false, released=false;
                long peak=0;
                while (GetOptional(actor,"TaskWork")!=null && steps++<9000)
                {
                    long before=(long)Get(order,"Inspected");
                    var position=body.position;
                    Step(context,input);
                    Require(body.position==position && !(bool)Get(order,"Recalling"),label+" no forced movement before native Update");
                    if (GetOptional(actor,"TaskTravel") is object travel && !(bool)Get(travel,"FollowOwner") &&
                        (Vector2)Get(travel,"Feet")!=body.Bottom) traveled=true;
                    var hand=GetOptional(actor,"TaskWorldHand");
                    bool outside=body.Hitbox.Right<=left*16;
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    // A hand may stay alive through cooldown. Count the native
                    // submissions, including repeated presses of that same hand.
                    if (hand!=null && (bool)Get(hand,"Submitted") && (uint)Get(hand,"NativeAt")==Main.GameUpdateCount)
                    {
                        if ((string)Get(hand,"Operation")=="mine")
                        {
                            var point=(Point)Get(hand,"Point");
                            Require(replace && point==new Point(left+missing.Single().X,top) &&
                                (body.Hitbox.Right<=point.X*16 || body.Hitbox.Left>=(point.X+1)*16),
                                "step aside before mining only the wrong floor block");
                            strikes++;
                        }
                        else
                        {
                            Require(!tunnel || outside && body.Hitbox.Right<=left*16,
                                "cross the only opening before the first solid blocks the three-tile-high tunnel");
                            if (width>64)
                            {
                                var point=(Point)Get(hand,"Point");
                                Require(point.X==left+width-1-uses,label+" retreat continuously across the seam");
                            }
                            uses++;
                        }
                    }
                    peak=Math.Max(peak,(long)Get(order,"Inspected")-before);
                    if (body.position!=position) movements++;
                    Require(Vector2.Distance(position,body.position)<32f,label+" continuous travel");
                    if (occupied && !released && body.inventory[12].stack<1000)
                    {
                        Require(!Main.tile[blockedX,floor-1].active(),"work around a temporary obstruction");
                        npc.active=false;
                        released=true;
                    }
                    if ((int)Get(navigator,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
                }
                int done=cells.Count(Done), debit=1000-body.inventory[12].stack, remaining=unsupported ? 1 : 0;
                long scanned=(long)Get(order,"Inspected");
                Console.WriteLine($"COMPANION fill {label} done={done}/{cells.Length} uses={uses} debit={debit} steps={steps} moves={movements} feet={body.Bottom} peak={peak} inspected={scanned}");
                Require(done==cells.Length-remaining && uses==missing.Length-remaining && debit==uses &&
                    (!replace || strikes>0) && (!occupied || released),label+" one use and one debit for each feasible missing tile");
                Require(unsupported ? !Main.tile[left,top].active() && (string)Get(job,"State")=="partial" &&
                    Get(order,"Gaps").ToString().Contains("Support") && Scene(host).Length==1 :
                    traveled && movements>0 && (!tunnel || body.Hitbox.Right<=left*16) &&
                    !body.Hitbox.Intersects(new Rectangle(left*16,top*16,width*16,height*16)) &&
                    (string)Get(job,"State")=="succeeded" && Scene(host).Length==0,label+" exit and actual projection result");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && following(),
                    label+" releases hand, travel and work");
                // The simple uninterrupted courses need discovery, post-use
                // rereads and at most a final verification sweep, not a full
                // rescan after each successful placement or while walking.
                Require(peak>0 && peak<=16 && (cells.Length<=64 || occupied || scanned<=3*cells.Length),
                    label+" bounded per-update and cross-page discovery");
                Step(context,input);
                Require((long)Get(order,"Inspected")==scanned,label+" no further scan after exit");
            }
            Build("fresh",new[]{"......","......","......","......","......","......"},3.8f,true);
            Build("trench",new[]{"......","......","......","###...","###..#","###..#"},3.8f,true);
            Build("plain",new[]{"......","......","......","###...","###..#","###..#"},3.8f);
            Build("room",new[]{".....",".   .",".   .",".   ."},2.5f);
            Build("tunnel",new[]{".",".","."},2.5f,tunnel:true);
            Build("occupied",Enumerable.Repeat(new string('.',13),5).ToArray(),6.5f,occupied:true);
            Build("unsupported",new[]{".    ","     ","    ."},2.5f,unsupported:true);
            Build("wide mirrored",Enumerable.Repeat(new string('.',13),5).ToArray(),6.5f,mirror:true);
            // A short strip spans two storage regions in one planning page.
            // A longer course on the same terrain still crosses two
            // work pages. Neither case should force the worker to backtrack.
            Build("strip",new[]{new string('.',67)},3.5f);
            Build("pages",new[]{new string('.',97)},3.5f);
            Build("floor conflict",new[]{"########!########"},8.5f);
        }
    }
}
