using HarmonyLib;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // A real worker has just qualified its own projectile. Overlay a
        // second player's attached index only while querying the permission
        // guard. No fake input or world operation reaches either player.
        private static void CheckConstructionSharedAnchor(object crew,Player body,Player owner,Projectile lease)
        {
            var point=lease.Center.ToTileCoordinates();
            var bounds=new BlueprintProjectionBounds(point.X,point.Y,1,1);
            var check=AccessTools.Method(crew.GetType(),"ReservedConstructionFooting");
            bool Reserved(Player worker) => (bool)check.Invoke(null,new object[]{bounds,worker});
            Require(!Reserved(body) && Reserved(null),"the exact worker owns the only exemption");
            int index=Main.maxProjectiles-1;
            while (index>=0 && Main.projectile[index].active) index--;
            Require(index>=0,"unused test projectile slot");
            var original=Main.projectile[index];
            int count=owner.grapCount, first=owner.grappling[0];
            try
            {
                var second=new Projectile { active=true,whoAmI=index,owner=owner.whoAmI,aiStyle=7 };
                second.ai[0]=2;
                second.Center=lease.Center;
                Main.projectile[index]=second;
                owner.grapCount=1;
                owner.grappling[0]=index;
                Require(Reserved(body),"a second player's attachment wins on the same tile");
                Call(crew,"RememberAttachedHooks",owner);
                owner.grapCount=0;
                owner.grappling[0]=-1;
                Require(Reserved(body),"the other player's hook survives scratch reset before ItemCheck");
            }
            finally
            {
                Main.projectile[index]=original;
                owner.grapCount=count;
                owner.grappling[0]=first;
            }
            Require(!Reserved(body),"the hand remains scoped to the original live projectile");
        }

        // Isolated guard cases after the native runs. Use only the fixture's
        // empty column and restore its zone snapshot, tiles and player pose.
        private static void CheckConstructionLandings(object crew,Player body)
        {
            const int x=100, floor=110, start=94;
            var method=AccessTools.Method(crew.GetType(),"CanLandAfterRemoval");
            var zones=AccessTools.Field(crew.GetType().Assembly.GetType(
                "JueMingR.TerrariaHost.Companions.CompanionZones",true),"current");
            var snapshot=zones.GetValue(null);
            var left=Main.tile[x-1,floor];
            var right=Main.tile[x+1,floor];
            var middle=Main.tile[x,100];
            var step=Main.tile[x,start];
            var neighbour=Main.tile[x-1,start];
            var position=body.position;
            var velocity=body.velocity;
            int fall=body.fallStart;
            bool Safe(int row=start)
            {
                body.Bottom=new Vector2(x*16+8,row*16);
                body.fallStart=(int)(body.position.Y/16);
                return (bool)method.Invoke(null,new object[]{body,new BlueprintProjectionBounds(x,row,1,1),row,null});
            }
            try
            {
                Main.tile[x-1,floor]=new Tile();
                Main.tile[x+1,floor]=new Tile();
                body.velocity=Vector2.Zero;
                Require(Safe(),"stationary worker can land on a single flat block");
                var protectedFloor=AccessTools.Method(crew.GetType(),"ProtectsConstructionFooting");
                var target=new object[]{new BlueprintProjectionBounds(x,floor,1,1)};
                Require((bool)protectedFloor.Invoke(null,target),"another hand cannot remove the sole arrival before gravity starts");
                body.velocity.Y=3;
                Require((bool)protectedFloor.Invoke(null,target),"another hand preserves the arrival in flight");
                body.velocity.Y=0;
                body.velocity.X=.75f;
                Require(!Safe(),"brake before committing to the narrow landing");
                body.velocity=Vector2.Zero;
                Require(!Safe(66),"a lethal landing is not a way out");
                Main.tile[x,100]=null;
                Require(!Safe(),"unknown shaft is not clear");
                Main.tile[x,100]=new Tile();
                Main.tile[x,100].liquid=255;
                Main.tile[x,100].lava(true);
                Require(!Safe(),"no drop through lava");
                Main.tile[x,100]=middle;
                NativeCompanionVerticalFollowChecks.PublishZone(crew,x,100,x,100,"Move");
                Require(!Safe(),"a movement exclusion blocks the shaft");
                Main.tile[x,start]=new Tile();
                NativeToolsChecks.Tile(x,start,TileID.Platforms);
                zones.SetValue(null,snapshot);
                Require(Safe(),"a solitary dry platform above known ground");
                Main.tile[x,start].liquid=255;
                Main.tile[x,start].lava(true);
                Require(!Safe(),"removing the platform does not remove its lava");
                Main.tile[x,start].lava(false);
                Main.tile[x,start].shimmer(true);
                Require(!Safe(),"removing the platform does not remove shimmer");
                Main.tile[x,start].liquid=0;
                Main.tile[x,start].shimmer(false);
                NativeCompanionVerticalFollowChecks.PublishZone(crew,x,start,x,start,"Move");
                Require(!Safe(),"the selected platform cell itself forbids entry");
                Main.tile[x-1,start]=new Tile();
                NativeToolsChecks.Tile(x-1,start,TileID.Stone);
                Require(Safe(),"same-height support prevents entering the removed cell");
            }
            finally
            {
                zones.SetValue(null,snapshot);
                Main.tile[x,100]=middle;
                Main.tile[x,start]=step;
                Main.tile[x-1,start]=neighbour;
                Main.tile[x-1,floor]=left;
                Main.tile[x+1,floor]=right;
                body.position=position;
                body.velocity=velocity;
                body.fallStart=fall;
            }
        }
    }
}
