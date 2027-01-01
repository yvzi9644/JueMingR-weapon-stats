using System;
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
        // The roof disappears under the worker. In the pit, the copper
        // pick cannot reach the midpoint from the bank. Read actual feet
        // on release, before any subsequent follow ticks.
        private static void ConstructionReturn(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            var terrain=Main.tile;
            var drops=Main.item;
            var hits=body.hitTile;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var behavior=profile.Behavior.Clone();
            var map=(RedRegionMap)Get(host,"redMap");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                if (GetOptional(Get(actor,"Mobility"),"Hook") is Projectile hook &&
                    hook.active && hook.owner==body.whoAmI && Main.projHook[hook.type])
                {
                    int prior=Main.ProjectileUpdateLoopIndex;
                    try { Main.ProjectileUpdateLoopIndex=hook.whoAmI; hook.Update(hook.whoAmI); }
                    finally { Main.ProjectileUpdateLoopIndex=prior; }
                }
                other.Update(other.whoAmI);
                if ((int)Get(nav,"routeJobId")>=0) System.Threading.Thread.Sleep(1);
            }
            // Geometry only. A final roof block can border a lower bank,
            // but an owner behind a one-tile barrier provides no passage.
            void CheckBank(int edge,int top,RedRegion red)
            {
                var feet=body.Bottom;
                var bank=owner.Bottom;
                body.Bottom=new Vector2((edge+.375f)*16,top*16);
                bool Available() => Call(crew,"OwnerExit",body,red,true) is Vector2 target &&
                    target==owner.Bottom && (bool)Call(crew,"ValidAlternateBank",body,red,target);
                foreach (bool half in new[]{false,true})
                {
                    for (int x=edge+2;x<=edge+3;x++)
                    {
                        NativeToolsChecks.Tile(x,top+2,TileID.Stone);
                        Main.tile[x,top+2].halfBrick(half);
                    }
                    owner.Bottom=new Vector2((edge+2.75f)*16,(top+2)*16+(half ? 8 : 0));
                    Require(Available(),"adjacent bank has native contact at its real height");
                    if (!half)
                    {
                        // The same contact is safe for the equipped worker
                        // alone. The owner's footwear cannot protect a crew.
                        var geared=new Player { active=true,whoAmI=body.whoAmI };
                        geared.armor[3].SetDefaults(ItemID.ObsidianSkull);
                        geared.ResetEffects();
                        geared.UpdateEquips(geared.whoAmI);
                        bool WithSkull() => (bool)Call(crew,"ValidAlternateBank",geared,red,owner.Bottom);
                        Main.tile[edge+2,top+2].type=TileID.Hellstone;
                        Require(geared.fireWalk && !body.fireWalk && WithSkull() && !Available(),
                            "only the equipped worker can return to hot stone");
                        Main.tile[edge+2,top+2].type=TileID.Spikes;
                        Require(!WithSkull() && !Available(),"neither worker can stand on spikes");
                        Main.tile[edge+2,top+2].type=TileID.Stone;
                    }
                    NativeToolsChecks.Tile(edge+1,top+1,TileID.Stone);
                    Require(!Available(),"an outside wall separates owner from the roof");
                    Main.tile[edge+1,top+1]=new Tile();
                    for (int x=edge+2;x<=edge+3;x++) Main.tile[x,top+2]=new Tile();
                    Require(!Available(),"the bank cannot survive removal of its support");
                }
                body.Bottom=feet;
                owner.Bottom=bank;
            }
            void Run(bool pit,int seam=0,int cover=0,ushort obstruction=0)
            {
                const int left=96,right=110,floor=100;
                bool covered=cover!=0;
                int top=pit || covered ? floor : floor-10;
                int bottom=covered ? floor+9 : pit ? floor+8 : floor;
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Call(host,"ClearProjection");
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                foreach (var item in body.inventory.Concat(body.armor).Concat(body.miscEquips)) item.TurnToAir();
                Main.item=Enumerable.Range(0,drops.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
                body.inventory[0].SetDefaults(pit ? ItemID.CopperPickaxe : ItemID.SolarFlarePickaxe);
                body.hitTile=new HitTile();
                body.itemTime=body.itemAnimation=body.toolTime=0;
                body.controlUseItem=body.channel=false;
                Main.tile=(Tile[,])terrain.Clone();
                for (int x=45;x<150;x++)
                for (int y=60;y<115;y++)
                {
                    Main.tile[x,y]=new Tile();
                    if (covered)
                    {
                        if (y>=bottom || (cover>0 ? x<left : x>right) && (y>=floor || y<=floor-4))
                            NativeToolsChecks.Tile(x,y,TileID.Stone);
                        continue;
                    }
                    if (y>=bottom || y>=floor && x<left) NativeToolsChecks.Tile(x,y,TileID.Stone);
                    if (pit && (x==left && y==floor+1 || x==right && y==bottom-1)) NativeToolsChecks.Tile(x,y,TileID.Mud);
                    if (!pit && y==top && (seam==0 ? x>=left && x<=right : x==(seam>0 ? left : right))) NativeToolsChecks.Tile(x,y,TileID.WoodBlock);
                }
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby before demolition");
                body.Bottom=new Vector2((pit ? left-1.5f : right-1.5f)*16,top*16);
                owner.Bottom=new Vector2((left-2)*16,floor*16);
                int X(int distance)=>cover>0 ? left+distance : right-distance;
                // The only job is a dig below the owner's covered bank.
                // The vine behind the exposed roof tile must survive.
                // A web in front or a harmful roof also rules out pulling
                // along the face after the diagonal approach is denied.
                if (covered)
                {
                    body.miscEquips[4].SetDefaults(ItemID.SpookyHook);
                    body.Bottom=new Vector2(X(4)*16+8,bottom*16);
                    owner.Bottom=new Vector2((cover>0 ? left-1.875f : right+2.875f)*16,floor*16);
                    NativeToolsChecks.Tile(X(7),bottom-1,TileID.Mud);
                    NativeToolsChecks.Tile(X(-2),floor-3,TileID.JungleVines);
                    if (obstruction!=0) NativeToolsChecks.Tile(X(-1),floor-(obstruction==TileID.Spikes ? 4 : 3),obstruction);
                }
                if (seam!=0)
                {
                    // Start just inside either end of the roof. A full tile
                    // of arrival slack would accept this spot without moving.
                    int boundary=(seam>0 ? left : right+1)*16;
                    body.Bottom=new Vector2(boundary+seam,top*16);
                    owner.Bottom=new Vector2(boundary-Math.Sign(seam)*owner.width*.5f,floor*16);
                }
                other.Bottom=new Vector2(59*16,floor*16);
                foreach (var p in new[]{body,owner,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<5;i++) Tick();
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,left,top,200,160);
                Call(host,"AcceptRedPointer",false,true,right,bottom-1,200,160);
                Call(host,"CommitRed");
                if (!pit && seam==0 && !covered) CheckBank(right,top,map.Regions.Single());
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int ticks=0,shots=0,life=body.statLife,reads=0;
                var mobility=Get(actor,"Mobility");
                long peak=0;
                bool visited=false,returning=false;
                while (ticks<2400 && GetOptional(actor,"TaskWork")!=null)
                {
                    ticks++;
                    long before=(long)Get(order,"Inspected");
                    visited|=pit && body.Bottom.Y==bottom*16 && Main.tile[left,floor+1].active();
                    if (seam!=0 && GetOptional(order,"Exit") is object exit)
                        returning|=(bool)Get(exit,"SideExit") && (bool)Get(exit,"Returning");
                    var feet=body.Bottom;
                    Tick();
                    if (covered)
                    {
                        if ((uint)Get(mobility,"Started")==Main.GameUpdateCount && Get(mobility,"Action").ToString()=="Hook") shots++;
                        reads=Math.Max(reads,(int)Get(nav,"AgilityCells"));
                    }
                    peak=Math.Max(peak,(long)Get(order,"Inspected")-before);
                    Require(!body.dead && (!covered || body.statLife>=life) &&
                        Vector2.Distance(feet,body.Bottom)<24 && peak<=96,
                        "bounded inspection and real travel to the outside bank");
                }
                Console.WriteLine($"COMPANION return pit={pit} seam={seam} visited={visited} ticks={ticks} feet={body.Bottom} peak={peak}");
                if (covered)
                {
                    Console.WriteLine($"COMPANION return cover={cover} block={obstruction} shots={shots} reads={reads}");
                    Require(reads<=1024 && body.statLife>=life && !Main.tile[X(7),bottom-1].active() &&
                        Main.tile[X(-2),floor-3].active() && following() && GetOptional(actor,"TaskTravel")==null &&
                        GetOptional(actor,"TaskWorldHand")==null && body.grappling[0]==-1,
                        "real dig, no cut vine, no damage and no controls left");
                    if (obstruction!=0)
                    {
                        Require(shots==0 && (string)Get(job,"State")=="partial" &&
                            Main.tile[X(-1),floor-(obstruction==TileID.Spikes ? 4 : 3)].active(),
                            "no covered shot through a web or into a spike");
                        return;
                    }
                    Require(shots==1 && Math.Abs(body.Bottom.X-owner.Bottom.X)<16 && body.velocity==Vector2.Zero,
                        "one hook into the opening and a real stop on the bank");
                }
                Require((string)Get(job,"State")=="succeeded" && following() &&
                    GetOptional(actor,"TaskTravel")==null && GetOptional(actor,"TaskWorldHand")==null &&
                    body.velocity.Y==0 && body.Bottom.Y==floor*16, "settled outside and released the job");
                if (covered) return;
                if (pit)
                {
                    Require(visited &&
                        body.Bottom.X<left*16 && Main.tile[left-1,floor].active() &&
                        !Main.tile[left,floor+1].active() && !Main.tile[right,bottom-1].active(),
                        "descend and clear the bottom, climb to the lip and remove the retained mud");
                    return;
                }
                if (seam!=0) Require(returning && body.velocity.X==0 &&
                    (seam>0 ? body.Hitbox.Right<=left*16 : body.Hitbox.Left>=(right+1)*16),
                    "walk clear of the near edge and stop before yielding to follow");
                Require((body.Hitbox.Right<=left*16 || body.Hitbox.Left>=(right+1)*16) &&
                    Enumerable.Range(left,right-left+1).All(x=>!Main.tile[x,top].active() && Main.tile[x,floor].active()),
                    "fully remove the upper work surface and walk back to the outside bank");
            }
            int type=new Item(ItemID.SpookyHook).shoot;
            bool priorHook=Main.projHook[type];
            try
            {
                Run(true);
                Run(false);
                Run(false,4);
                Run(false,-6);
                Main.projHook[type]=ContentSamples.ProjectilesByType[type].aiStyle==7;
                Run(false,cover:1);
                Run(false,cover:-1);
                Run(false,cover:1,obstruction:TileID.Cobweb);
                Run(false,cover:-1,obstruction:TileID.Spikes);
            }
            finally
            {
                Main.projHook[type]=priorHook;
                foreach (var region in map.Regions.ToArray()) Call(host,"RetireRedRegion",region);
                Main.tile=terrain;
                Main.item=drops;
                body.hitTile=hits;
                Call(crew,"SetBehavior",profile.Id,behavior);
            }
        }
    }
}
