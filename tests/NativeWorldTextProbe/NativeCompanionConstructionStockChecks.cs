using System;
using System.Linq;
using System.Reflection;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void ConstructionStock(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int x=100, floor=110, slot=11;
            var hooks=actor.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionHooks",true);
            var enter=hooks.GetMethod("Enter",BindingFlags.Static|BindingFlags.NonPublic);
            var memory=Get(Get(context,"Companions"),"SharedWorldMemory");
            // The station suite restores the original pool in its finally.
            // These orders share only their own drops, all collected in play.
            Main.item=Enumerable.Range(0,Main.item.Length).Select(i=>new WorldItem{whoAmI=i}).ToArray();
            Run("same");
            Run("replace",item=>body.inventory[slot]=item.Clone());
            Run("decrease",item=>item.stack=11);
            Run("swap",item=>{body.inventory[slot]=new Item();body.inventory[slot-1]=item;});
            Run("reserve",item=>item.favorited=true);
            Run("style",item=>item.placeStyle++);

            void Tick()
            {
                Step(context,input);
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
            }

            void Run(string label,Action<Item> change=null)
            {
                Call(host,"ClearProjection");
                for (int i=42;i<155;i++)
                for (int j=45;j<119;j++)
                {
                    Main.tile[i,j].ClearEverything();
                    if (j>=floor) NativeToolsChecks.Tile(i,j,TileID.Stone);
                }
                foreach (var item in body.inventory) item.TurnToAir();
                var stock=body.inventory[slot]=new Item(ItemID.DirtBlock);
                stock.stack=12;
                owner.Bottom=body.Bottom=new Vector2((x+.5f)*16,floor*16);
                other.Bottom=new Vector2(55*16,floor*16);
                foreach (var p in new[]{owner,body,other})
                {
                    p.velocity=Vector2.Zero;
                    p.fallStart=p.fallStart2=(int)(p.position.Y/16);
                }
                Call(Get(Get(actor,"Behavior"),"Navigator"),"ResetPosition");
                Call(Get(actor,"Mobility"),"Reset",Get(actor,"Generation"));
                Place(context,host,input,Asset(host,
                    new CaptureCell{X=15,Layers=CaptureLayer.Tile,TileType=TileID.Dirt},
                    new CaptureCell{X=0,Y=1,Layers=CaptureLayer.Tile,TileType=TileID.Stone}),x,floor-1);
                Until(context,input,()=>(bool)Get(memory,"Ready"));
                // Give the worker a genuine reserved drop. Only Player.Update
                // may pick it up while the chosen material is still unissued.
                NativeToolsChecks.Tile(x+5,floor-1,TileID.Dirt);
                using ((IDisposable)enter.Invoke(null,new object[]{actor,body.Center,true,false}))
                    WorldGen.KillTile(x+5,floor-1);
                var drop=Main.item.Single(it=>it.active && it.type==ItemID.DirtBlock);
                dispatch();
                var job=Get(actor,"TaskWork");
                var state=Get(Get(job,"Current"),"State");
                int steps=0;
                while (++steps<=300 && stock.stack==12 && GetOptional(actor,"TaskWork")!=null) Tick();
                var work=Get(state,"Work");
                Require(!drop.active && stock.stack==13 && (int)Get(work,"Quantity")==12 &&
                    GetOptional(actor,"TaskWorldHand")==null,"native pickup in flight "+label);
                change?.Invoke(stock);
                Tick();
                bool kept=ReferenceEquals(GetOptional(state,"Work"),work);
                Require(kept==(change==null) && (int)Get(work,"Quantity")== (kept ? 13 : 12) &&
                    !Main.tile[x+15,floor-1].active() && GetOptional(actor,"TaskWorldHand")==null,
                    "continue only with the same admitted material "+label);
                while (++steps<=450 && GetOptional(actor,"TaskWork")!=null) Tick();
                var actual=Main.tile[x+15,floor-1];
                Console.WriteLine($"STOCK {label} steps={steps} kept={kept} state={Get(job,"State")} stock={stock.stack}");
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null && following() &&
                    (kept ? actual.active() && actual.type==TileID.Dirt && stock.stack==12 && (string)Get(job,"State")=="succeeded" :
                        !actual.active()),"single placement with one real debit or no authorized placement "+label);
            }
        }
    }
}
