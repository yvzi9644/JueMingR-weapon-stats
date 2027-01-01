using System;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void ConstructionAccess(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            void Scene(int floor,int row,int wall=0)
            {
                if (body.mount.Active) body.mount.Dismount(body);
                Call(host,"ClearProjection");
                for (int x=42;x<155;x++)
                for (int y=45;y<=120;y++)
                {
                    Main.tile[x,y].ClearEverything();
                    if (y>=floor || wall!=0 && (y==90 || x==wall && y>90))
                        NativeToolsChecks.Tile(x,y,TileID.Dirt);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                body.armor[3]=new Item();
                body.armor[4]=new Item();
                body.miscEquips[3]=new Item();
                body.miscEquips[4]=new Item();
                body.hitTile=new HitTile();
                body.statLife=100;
                body.immune=false;
                body.immuneTime=0;
                owner.Bottom=new Vector2((wall==0 ? 78 : 91)*16,floor*16);
                other.Bottom=new Vector2(59*16,floor*16);
                body.Bottom=new Vector2(86.5f*16,row*16);
                foreach (var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
            }
            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
            }

            // Match Main's player slot order, then actual hook updates and
            // finally the runtime postfix. In particular a continued pick
            // runs between the owner's scratch reset and the projectile pass.
            var mobility=Get(actor,"Mobility");
            void WorldStep(Projectile grapple=null,Action afterOwner=null)
            {
                NativeToolExecutionChecks.Sample(context,input,new Vector2(480,540),false);
                NativeQuickItemChecks.BeginWorldStep();
                owner.Update(owner.whoAmI);
                afterOwner?.Invoke();
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                if (grapple?.active==true) grapple.Update(grapple.whoAmI);
                if (GetOptional(mobility,"Hook") is Projectile live && live.active) live.Update(live.whoAmI);
                Call(context,"UpdateRuntime");
            }

            // Only the red selection's empty top margin changes. If its
            // parity dictates when we drop, one of each pair is stranded.
            foreach (var layers in new[]{(top:94,row:94),(top:82,row:82),(top:84,row:94)})
            foreach (int margin in new[]{0,1})
            {
                int row=layers.row, top=layers.top;
                Scene(112,top);
                body.inventory[0].SetDefaults(ItemID.IronPickaxe);
                body.miscEquips[4]=new Item(ItemID.GrapplingHook);
                if (top!=row)
                {
                    // The unselected cap leaves just one way down. Clearing
                    // its support cannot authorize the next storey's floor.
                    NativeToolsChecks.Tile(86,top,TileID.Stone);
                    for (int x=84;x<=88;x++)
                    for (int y=top-6;y<=top-2;y++)
                        if (x==84 || x==88 || y==top-6) NativeToolsChecks.Tile(x,y,TileID.Dirt);
                }
                NativeToolsChecks.Tile(86,row,TileID.Stone);
                NativeToolsChecks.Tile(90,row,TileID.Stone);
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,70,top-margin,200,160);
                Call(host,"AcceptRedPointer",false,true,112,111,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0;
                while (++steps<=600 && GetOptional(actor,"TaskWork")!=null)
                {
                    long before=(long)Get(order,"Inspected");
                    WorldStep();
                    Require((long)Get(order,"Inspected")-before<=96,"support ordering shares the red discovery budget");
                    Require(Main.tile[86,row].active() || !Main.tile[90,row].active(),"work across before dropping");
                    Require(top==row || !Main.tile[86,top].active() || Main.tile[90,row].active(),"open the upper floor first");
                }
                for (int i=0;i<100;i++) WorldStep();
                Console.WriteLine($"ACCESS top={top} drop={112-row} margin={margin} steps={steps} state={Get(job,"State")} life={body.statLife}");
                Require(!Main.tile[86,top].active() && !Main.tile[86,row].active() && !Main.tile[90,row].active() && !body.dead &&
                    (string)Get(job,"State")=="succeeded" && following(),"native red hand clears the stones and survives the fall");
            }

            // The back wall can sit beyond the old short lane test. The
            // closing tile leaves 32 px, less than the standing body.
            foreach (int wall in new[]{83,79,49})
            {
                Scene(94,94,wall);
                body.inventory[0].SetDefaults(ItemID.StoneBlock);
                body.inventory[0].stack=5;
                Place(context,host,input,Asset(host,new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone}),88,93);
                dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0;
                while (++steps<=900 && GetOptional(actor,"TaskWork")!=null)
                {
                    Tick();
                    if (Main.tile[88,93].active()) Require(body.Hitbox.Left>=89*16,"leave before sealing the passage");
                }
                for (int i=0;i<120;i++) Tick();
                Console.WriteLine($"ACCESS tunnel={wall} steps={steps} state={Get(job,"State")} after={body.Bottom} stock={body.inventory[0].stack}");
                Require((string)Get(job,"State")=="succeeded" && following() && body.Hitbox.Left>=89*16 &&
                    Main.tile[88,93].active() && Main.tile[88,93].type==TileID.Stone && body.inventory[0].stack==4,
                    "one placement and debit on the open side with real follow afterwards");
                Call(host,"ClearProjection");
            }

            // A one-tile recess is not a way around a block in the middle
            // of a four-high tunnel. In the open control the route back to
            // the owner must remain usable, without forcing an extra trip.
            foreach (bool sealedEnd in new[]{true,false})
            {
                Scene(94,94);
                for (int x=42;x<155;x++) NativeToolsChecks.Tile(x,89,TileID.Dirt);
                if (sealedEnd)
                    for (int y=90;y<94;y++) NativeToolsChecks.Tile(79,y,TileID.Dirt);
                Main.tile[88,92].wall=WallID.DirtUnsafe;
                body.inventory[0].SetDefaults(ItemID.StoneBlock);
                body.inventory[0].stack=5;
                Place(context,host,input,Asset(host,new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone}),88,92);
                owner.Bottom=new Vector2((sealedEnd ? 91 : 86)*16,94*16);
                dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0;
                while (++steps<=900 && GetOptional(actor,"TaskWork")!=null)
                {
                    Tick();
                    if (Main.tile[88,92].active())
                        Require(sealedEnd ? body.Hitbox.Left>=89*16 : body.Hitbox.Right<=88*16,
                            "finish on the open side in a four-high tunnel");
                }
                Require((string)Get(job,"State")=="succeeded" && following() && Main.tile[88,92].active() &&
                    body.inventory[0].stack==4,"clearance is measured for the whole body without blocking an open lane");
                Console.WriteLine($"ACCESS four-high sealedEnd={sealedEnd} steps={steps} feet={body.Bottom}");
                Call(host,"ClearProjection");
            }

            // Height in the room does not determine whether the body
            // can pass the lintel after placing the sill. Keep one case
            // where a full-height gap remains, and mirror the low hall.
            foreach (var room in new[]{(side:1,width:7,height:6,hall:0,gap:3),
                (side:-1,width:10,height:8,hall:2,gap:3),(side:1,width:7,height:6,hall:2,gap:4)})
            {
                Scene(94,94);
                int ceiling=93-room.height;
                for (int d=0;d<=room.width+room.hall+1;d++)
                for (int y=ceiling;y<94;y++)
                    if (y==ceiling || d>room.width+room.hall || d<=room.hall && y<94-room.gap)
                        NativeToolsChecks.Tile(88-d*room.side,y,TileID.Dirt);
                body.Bottom=new Vector2((88.5f-2*room.side)*16,94*16);
                owner.Bottom=new Vector2((88.5f+3*room.side)*16,94*16);
                body.inventory[0].SetDefaults(ItemID.StoneBlock);
                body.inventory[0].stack=5;
                Place(context,host,input,Asset(host,new CaptureCell{Layers=CaptureLayer.Tile,TileType=TileID.Stone}),88,93);
                dispatch();
                var job=Get(actor,"TaskWork");
                bool? outside=null;
                int steps=0;
                while (++steps<=900 && GetOptional(actor,"TaskWork")!=null)
                {
                    Tick();
                    if (!outside.HasValue && Main.tile[88,93].active())
                        outside=room.side>0 ? body.Hitbox.Left>=89*16 : body.Hitbox.Right<=88*16;
                }
                for (int i=0;i<120;i++) Tick();
                Console.WriteLine($"ACCESS lintel={room} outside={outside} steps={steps} feet={body.Bottom}");
                Require(outside==(room.gap==3) && (string)Get(job,"State")=="succeeded" && following() &&
                    body.inventory[0].stack==4 && (body.Bottom.X-88.5f*16)*room.side>16,
                    "leave before closing the only doorway, or use the remaining passage after placing the sill");
                Call(host,"ClearProjection");
            }

            // Check the shared foreground guard without any active order,
            // including a bystander moving in after a legal candidate search.
            Scene(112,112);
            NativeToolsChecks.Tile(89,94,TileID.Stone);
            Call(host,"ToggleRed");
            Call(host,"AcceptRedPointer",true,false,89,94,200,160);
            Call(host,"AcceptRedPointer",false,true,89,94,200,160);
            Call(host,"CommitRed");
            var region=((RedRegionMap)Get(host,"redMap")).At(89,94);
            var candidate=new object[]{region,89,94,(ushort)0,null,body};
            Require((bool)Call(host,"TryCrewDemolition",candidate),"unoccupied floor is available");
            var current=AccessTools.Method(host.GetType(),"DemolitionCurrent",new[]{candidate[4].GetType()});
            bool Allowed() => (bool)current.Invoke(host,new[]{candidate[4]});
            Require(Allowed(),"same foreground still available");
            owner.Bottom=new Vector2(89.5f*16,94*16);
            Require(!Allowed(),"sole local player footing");
            other.Bottom=owner.Bottom;
            owner.Bottom=new Vector2(78*16,112*16);
            Require(!Allowed(),"sole idle companion footing");
            body.Bottom=other.Bottom;
            Require(!Allowed(),"co-standing worker cannot exempt the other player");

            // Component check of the contact/terrain distinction. Model a
            // single attached native index only during the synchronous read.
            var landing=body.Bottom;
            body.Bottom=new Vector2(86.5f*16,112*16);
            other.Bottom=new Vector2(59*16,112*16);
            Require(Allowed(),"clear again when the occupants step away");
            var gone=AccessTools.Method(actor.GetType().DeclaringType,"LandingGone");
            bool Gone() => (bool)gone.Invoke(null,new object[]{body,landing});
            int index=Array.FindIndex(Main.projectile,p=>p!=null && !p.active);
            Require(index>=0 && index<Main.maxProjectiles && body.grapCount==0,"free test grapple slot");
            var original=Main.projectile[index];
            int scratch=body.grappling[0];
            try
            {
                var hook=new Projectile{whoAmI=index,owner=body.whoAmI,active=true,aiStyle=7};
                hook.ai[0]=2;
                hook.Center=landing+new Vector2(0,8);
                Main.projectile[index]=hook;
                body.grappling[0]=index;
                body.grapCount=1;
                Require(!Allowed() && !Gone(),"attached anchor and intact remote exit remain protected");
                hook.active=false;
                Require(Allowed(),"stale scratch does not protect a released anchor");
                Main.tile[89,94].ClearEverything();
                Require(Gone(),"a removed landing is real terrain loss");
            }
            finally
            {
                Main.projectile[index]=original;
                body.grappling[0]=scratch;
                body.grapCount=0;
                Call(host,"RetireRedRegion",region);
            }
            Console.WriteLine("ACCESS recheck sole player, idle crew, shared footing, attached and released anchor, remote landing");

            // The first hit must not transfer its live pick to the second
            // tile while the owner is hanging from it. Release during the
            // very same scratch gap, then finish by ordinary native hits.
            Scene(112,104);
            body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
            NativeToolsChecks.Tile(86,104,TileID.Stone);
            NativeToolsChecks.Tile(89,102,TileID.Stone);
            NativeToolsChecks.Tile(90,102,TileID.Stone);
            owner.Bottom=new Vector2(90.5f*16,112*16);
            Call(host,"ToggleRed");
            Call(host,"AcceptRedPointer",true,false,70,102,200,160);
            Call(host,"AcceptRedPointer",false,true,112,102,200,160);
            Call(host,"CommitRed");
            var strip=((RedRegionMap)Get(host,"redMap")).At(90,102);
            var gear=owner.miscEquips[4];
            try
            {
                var tool=owner.miscEquips[4]=new Item(ItemID.GrapplingHook);
                int slot=Projectile.NewProjectile(owner.GetProjectileSource_Item(tool),owner.Center,
                    new Vector2(0,-11),tool.shoot,0,0,owner.whoAmI);
                var grapple=Main.projectile[slot];
                for (int i=0;i<55;i++) WorldStep(grapple);
                Require(owner.whoAmI<body.whoAmI && owner.grapCount==1 && owner.grappling[0]==slot &&
                    grapple.ai[0]==2 && grapple.Center.ToTileCoordinates()==new Point(90,102),"native owner grapple attached first");
                dispatch();
                var job=Get(actor,"TaskWork");
                bool Permitted() => (bool)Call(host,"TryCrewDemolition",strip,90,102,(ushort)0,null,body);
                int held=0;
                void CheckWindow()
                {
                    Require(owner.grapCount==0 && owner.grappling[0]==-1 && grapple.active && grapple.ai[0]==2 &&
                        !Permitted(),"owner scratch cleared, live anchor still protected");
                    if (Main.tile[89,102].active() || ++held<4) return;
                    owner.RemoveAllGrapplingHooks();
                    Require(Permitted(),"same-step native release immediately frees the old anchor");
                }
                for (int i=0;i<60 && held<4;i++)
                {
                    WorldStep(grapple,CheckWindow);
                    var hand=GetOptional(actor,"TaskWorldHand");
                    Require(Main.tile[90,102].active() && (hand==null ||
                        (Point)Get(hand,"Point")!=new Point(90,102)),"no swing inheritance onto occupied anchor");
                }
                for (int i=0;i<180 && GetOptional(actor,"TaskWork")!=null;i++) WorldStep();
                Require(held==4 && !Main.tile[90,102].active() && (string)Get(job,"State")=="succeeded" &&
                    following(),"formerly protected anchor clears after native release");
                Console.WriteLine("ACCESS native owner hook protected across continued swing, released and cleared");
            }
            finally
            {
                owner.RemoveAllGrapplingHooks();
                owner.miscEquips[4]=gear;
            }
        }
    }
}
