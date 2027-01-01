using System;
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
        private static void ConstructionShortWing(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action tick)
        {
            // The stone outside the red region clips the worker's right
            // shoulder on a vertical pull. A hook shot needs a real sidestep.
            const int column=134,row=71,floor=96;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var mobility=Get(actor,"Mobility");
            Terraria.Initializers.WingStatsInitializer.Load();
            body.RemoveAllGrapplingHooks();
            body.statLife=body.statLifeMax2;
            Call(host,"ClearProjection");
            for (int x=42;x<155;x++)
            for (int y=45;y<119;y++)
            {
                Main.tile[x,y]=new Tile();
                if (y>=floor) NativeToolsChecks.Tile(x,y,TileID.Dirt);
            }
            NativeToolsChecks.Tile(column,row,TileID.WoodBlock);
            Main.tile[column,row].slope(3);
            NativeToolsChecks.Tile(column+1,row+5,TileID.Stone);
            foreach (var slot in body.inventory) slot.TurnToAir();
            foreach (var slot in body.armor) slot.TurnToAir();
            body.inventory[0].SetDefaults(ItemID.IronPickaxe);
            body.armor[3]=new Item(ItemID.CreativeWings);
            body.miscEquips[4]=new Item(ItemID.ThornHook);
            Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
            }),"short wing trial from standby");
            body.Bottom=new Vector2(column*16+8,floor*16);
            owner.Bottom=new Vector2(94*16+8,floor*16);
            other.Bottom=new Vector2(48*16,floor*16);
            foreach (var p in new[]{owner,body,other})
            {
                p.velocity=Vector2.Zero;
                p.fallStart=p.fallStart2=(int)(p.position.Y/16);
            }
            Call(Get(Get(actor,"Behavior"),"Navigator"),"ResetPosition");
            Call(mobility,"Reset",Get(actor,"Generation"));
            NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
            for (int i=0;i<3;i++) tick();
            Require(body.wingTimeMax==25 && body.wingTime==25,"original full fledgling wings");
            Call(host,"ToggleRed");
            Call(host,"AcceptRedPointer",true,false,55,64,200,160);
            Call(host,"AcceptRedPointer",false,true,column,floor-1,200,160);
            Call(host,"CommitRed");
            var order=dispatch();
            var job=Get(actor,"TaskWork");
            int ticks=0,life=body.statLife;
            bool walked=false,latched=false;
            while (++ticks<=1000 && GetOptional(actor,"TaskWork")!=null)
            {
                var before=body.Bottom;
                tick();
                var hook=(Projectile)GetOptional(mobility,"Hook");
                if (hook?.active==true)
                    latched|=walked && hook.ai[0]==2 && hook.Center.ToTileCoordinates()==new Point(column,row);
                else if (body.Bottom.Y==floor*16 && body.Center.X<column*16-8) walked=true;
                Require(Vector2.Distance(before,body.Bottom)<24,"continuous movement to the launch point");
            }
            Console.WriteLine($"SUPPORT short-wing ticks={ticks} walked={walked} latched={latched} state={Get(job,"State")}");
            Require(latched && !(bool)Get(order,"Recalling") && (string)Get(job,"State")=="succeeded" &&
                !Main.tile[column,row].active() && Main.tile[column+1,row+5].active() &&
                body.statLife==life && body.Bottom.Y==floor*16 && following() &&
                GetOptional(actor,"TaskTravel")==null && GetOptional(actor,"TaskWorldHand")==null,
                "insufficient wing lift preserves the approach, removes only the hanging slope and lands");
        }
    }
}
