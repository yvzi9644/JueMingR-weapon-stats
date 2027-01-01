using System;
using HarmonyLib;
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
        // A two-tile diagonal has a flat upper face and a sloped underside.
        // Move the outer foot less than one pixel across the next column.
        // Neither pose should require falling away and grappling back.
        private static void ConstructionLip(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action tick)
        {
            const int left=55,top=73,floor=96;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var mobility=Get(actor,"Mobility");
            foreach (float start in new[]{56.34245f,56.38474f,60.08f})
            {
                bool below=start>60;
                body.RemoveAllGrapplingHooks();
                Call(host,"ClearProjection");
                for (int x=42;x<155;x++)
                for (int y=45;y<119;y++)
                {
                    Main.tile[x,y]=new Tile();
                    if (y>=floor) NativeToolsChecks.Tile(x,y,TileID.Stone);
                }
                for (int i=below ? 4 : 1;i<=(below ? 6 : 8);i++)
                {
                    NativeToolsChecks.Tile(left+i+1,top+i,TileID.WoodBlock);
                    if (below && i==4) continue;
                    NativeToolsChecks.Tile(left+i,top+i,TileID.WoodBlock);
                    Main.tile[left+i,top+i].slope(4);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                body.statLife=body.statLifeMax2;
                body.immune=false;
                body.immuneTime=0;
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby before diagonal work");
                body.Bottom=new Vector2(start*16,(below ? floor : top+1)*16);
                owner.Bottom=new Vector2(53.25f*16,floor*16);
                other.Bottom=new Vector2(45*16,floor*16);
                foreach (var player in new[]{owner,body,other})
                {
                    player.velocity=Vector2.Zero;
                    player.fallStart=player.fallStart2=(int)(player.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<4;i++) tick();
                Require(Math.Abs(body.Bottom.X-start*16)<.01f,"preserve the fractional footing");
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,top,200,160);
                // Retain the original extent down to the owner's ground
                // level. A high remnant alone is outside dispatch range.
                Call(host,"AcceptRedPointer",false,true,left+86,floor-1,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0,shots=0;
                bool live=false,underside=false;
                while (++steps<=1200 && GetOptional(actor,"TaskWork")!=null)
                {
                    long read=(long)Get(order,"Inspected");
                    var hook=(Projectile)GetOptional(mobility,"Hook");
                    bool attached=hook?.active==true && hook.ai[0]==2 &&
                        hook.Center.ToTileCoordinates()==new Point(left+5,top+5);
                    if (hook?.active==true && !live) shots++;
                    live=hook?.active==true;
                    tick();
                    if (attached && !Main.tile[left+5,top+5].active()) underside=true;
                    Require((long)Get(order,"Inspected")-read<=96 && !body.dead,"bounded work on diagonal");
                }
                int remaining=0;
                for (int x=left;x<=left+9;x++)
                for (int y=top;y<=top+8;y++) if (Main.tile[x,y].active()) remaining++;
                Console.WriteLine($"LIP start={start} steps={steps} shots={shots} underside={underside} remaining={remaining}");
                Require(remaining==0 && (string)Get(job,"State")=="succeeded" && following() &&
                    body.statLife==body.statLifeMax2 && body.Bottom.Y==floor*16 &&
                    (below ? underside && shots<=2 : shots==0),"clear diagonal from the lip or its reachable underside");
                // Use a detached order to verify the end message without
                // changing the live scan or simulating a player's movement.
                var blocked=Activator.CreateInstance(order.GetType(),true);
                Set(blocked,"Site",Get(order,"Site"));
                Set(blocked,"Gaps",Enum.Parse(Get(order,"Gaps").GetType(),"Occupied"));
                var message=(string)AccessTools.Method(crew.GetType(),"RemainingWork").Invoke(null,new[]{blocked,false});
                Require(message=="本次施工结束，有人正在经过待拆位置。","distinguish temporary occupation from an invalid shape");
            }
            ConstructionCorner(host,input,actor,crew,owner,body,other,dispatch,following,tick);
        }

        // Only the flat block is selected. A 20px body centred 6px from
        // its left edge misses the neighbouring slope; 7px overlaps it.
        // Mirror the ledge, not the worker's input, to exercise both ways.
        private static void ConstructionCorner(object host,object input,object actor,object crew,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action tick)
        {
            var profile=(CompanionProfile)Get(actor,"Profile");
            var map=(JueMingR.Features.Blueprint.RedRegionMap)Get(host,"redMap");
            body.RemoveAllGrapplingHooks();
            body.miscEquips[4]=new Item();
            Run("shared",-2);
            Run("leave",-2);
            Run("edge",-2);
            Run("flush",6);
            Run("one-pixel",7);
            Run("centre",8);
            Run("mirror",8,-1);
            Run("cliff",8);

            void Run(string name,int offset,int side=1)
            {
                const int top=73;
                bool shared=name=="shared" || name=="leave", deep=name=="cliff";
                int x=side>0 ? 140 : 55, floor=deep ? 119 : 96;
                Vector2 Feet(int dx,int row) => new Vector2(x*16+dx,row*16);
                for (int i=42;i<155;i++)
                for (int j=45;j<=120;j++)
                {
                    Main.tile[i,j]=new Tile();
                    if (j>=floor) NativeToolsChecks.Tile(i,j,TileID.Stone);
                }
                NativeToolsChecks.Tile(x,top,TileID.WoodBlock);
                NativeToolsChecks.Tile(x+side,top,TileID.WoodBlock);
                byte slope=(byte)(side>0 ? 3 : 4);
                Main.tile[x+side,top].slope(slope);
                if (name=="leave") NativeToolsChecks.Tile(x-2,top,TileID.WoodBlock);
                foreach (var item in body.inventory) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                body.statLife=deep ? 20 : body.statLifeMax2;
                body.immune=false;
                body.immuneTime=0;
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby before corner work");
                body.Bottom=Feet(offset,top);
                owner.Bottom=shared ? Feet(6,top) : name=="edge" ? Feet(25,top) : Feet(8,floor);
                other.Bottom=Feet((45-x)*16,floor);
                foreach (var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(Get(Get(actor,"Behavior"),"Navigator"),"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<4;i++) tick();
                Require(body.Bottom==Feet(offset,top) && body.width==20,"preserve the corner pose");
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,55,top,200,160);
                Call(host,"AcceptRedPointer",false,true,140,floor-1,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int t=0,cut=0;
                float shift=0;
                while (GetOptional(actor,"TaskWork")!=null && ++t<=800)
                {
                    // Move the bystander only. The same worker and order
                    // must finish without another press of the start button.
                    if (name=="leave" && t==90)
                    {
                        Require(!Main.tile[x-2,top].active(),"other reachable work precedes the wait");
                        owner.Bottom=Feet(6,floor);
                        owner.fallStart=owner.fallStart2=(int)(owner.position.Y/16);
                    }
                    var before=body.Bottom;
                    long read=(long)Get(order,"Inspected");
                    tick();
                    Require(!body.dead && (long)Get(order,"Inspected")-read<=96 &&
                        Main.tile[x+side,top].active() && Main.tile[x+side,top].slope()==slope,
                        "bounded corner scan preserves the outside slope");
                    if (name=="edge") Require(owner.Bottom==Feet(25,top),"outside flat top still supports its occupant");
                    if (cut==0)
                    {
                        Require(Math.Abs(body.Bottom.X-before.X)<16,"no teleport to adjust footing");
                        if (!Main.tile[x,top].active()) { cut=t; shift=side*(x*16+offset-before.X); }
                    }
                }
                var result=(string)Call(crew,"ConstructionResult",profile);
                Console.WriteLine($"CORNER {name} t={t} cut={cut} shift={shift} result={result}");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    GetOptional(actor,"TaskTravel")==null && following(),"corner order releases control");
                if (name=="shared" || deep)
                {
                    Require(cut==0 && body.Bottom==Feet(offset,top) && (string)Get(job,"State")=="partial" &&
                        (deep ? result.Contains("无法确认拆除后的安全落点") :
                            t>90 && result.Contains("你正站在需要拆除的方块上") && result.Contains("让开")),
                        "protect the last support and explain who needs it: "+name);
                    Require((bool)Call(host,"RetireRedRegion",map.At(x,top)),"retire retained corner");
                }
                else
                    Require(cut>0 && (name!="leave" || cut>=90) && (offset<=6 || shift>0 && shift<16) &&
                        (string)Get(job,"State")=="succeeded" && body.Bottom.Y==floor*16 &&
                        map.At(x,top)==null,"remove flat block from a legal footing and land: "+name);
            }
        }
    }
}
