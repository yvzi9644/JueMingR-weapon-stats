using System;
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
        // A rapid native pick can reach the next support again before
        // touchdown. Keep the same red shaft and change only its bottom.
        private static void ConstructionDropChain(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following,Action tick)
        {
            const int x=100, top=80, lower=84;
            var crew=Get(context,"Companions");
            var profile=(CompanionProfile)Get(actor,"Profile");
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var mobility=Get(actor,"Mobility");
            body.miscEquips[4]=new Item();
            foreach (int floor in new[]{96,119})
            {
                Call(host,"ClearProjection");
                for (int i=42;i<155;i++)
                for (int y=45;y<=120;y++)
                {
                    Main.tile[i,y]=new Tile();
                    if (y>=floor || i==x && (y==top || y==lower)) NativeToolsChecks.Tile(i,y,TileID.Stone);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                body.inventory[0].SetDefaults(ItemID.SolarFlarePickaxe);
                body.statLife=20;
                body.immune=false;
                body.immuneTime=0;
                Require((bool)Call(crew,"SetBehavior",profile.Id,new CompanionBehavior {
                    Follow=false,AttackEnabled=false,HealthRecoveryEnabled=false,AutoTeleportEnabled=false
                }),"standby before two-step drop");
                body.Bottom=new Vector2(x*16+8,top*16);
                owner.Bottom=new Vector2(x*16+8,floor*16);
                other.Bottom=new Vector2(45*16,floor*16);
                foreach (var player in new[]{owner,body,other})
                {
                    player.velocity=Vector2.Zero;
                    player.fallStart=player.fallStart2=(int)(player.position.Y/16);
                }
                Call(nav,"ResetPosition");
                Call(mobility,"Reset",Get(actor,"Generation"));
                NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                for (int i=0;i<3;i++) tick();
                Call(host,"ToggleRed");
                Call(host,"AcceptRedPointer",true,false,x,top,200,160);
                Call(host,"AcceptRedPointer",false,true,x,floor-1,200,160);
                Call(host,"CommitRed");
                var order=dispatch();
                var job=Get(actor,"TaskWork");
                int steps=0,first=0,second=0,arrival=0;
                while (++steps<=600 && GetOptional(actor,"TaskWork")!=null && !body.dead)
                {
                    long read=(long)Get(order,"Inspected");
                    tick();
                    if (!Main.tile[x,top].active() && first==0) first=steps;
                    if (!Main.tile[x,lower].active() && second==0) second=steps;
                    if (body.Bottom.Y==lower*16 && body.velocity.Y==0 && arrival==0) arrival=steps;
                    Require((long)Get(order,"Inspected")-read<=96,"bounded work through a fall");
                }
                // Player.Update can settle damage on the next update after
                // first reaching ground, even after returning to follow.
                for (int i=0;i<3 && !body.dead;i++) tick();
                Console.WriteLine($"DROP floor={floor} first={first} second={second} landed={arrival} feet={body.Bottom} life={body.statLife} dead={body.dead} job={Get(job,"State")}");
                Require(first>0 && !body.dead && body.statLife>=20 && following(),"real landing survives the first support");
                if (floor==96)
                    Require(second>first && body.Bottom.Y==floor*16 && (string)Get(job,"State")=="succeeded",
                        "clear both steps when the floor is safe");
                else
                {
                    Require(second==0 && arrival>first && Main.tile[x,lower].active() && (string)Get(job,"State")=="partial",
                        "never inherit a swing onto the only safe arrival");
                    Require((bool)Call(host,"RetireRedRegion",((RedRegionMap)Get(host,"redMap")).At(x,lower)),
                        "retire the protected landing fixture");
                }
            }
        }
    }
}
