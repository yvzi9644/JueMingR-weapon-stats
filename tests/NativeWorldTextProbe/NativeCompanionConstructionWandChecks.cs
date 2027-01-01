using System;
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
        private static void ConstructionWands(object context,object host,object input,object actor,
            Player owner,Player body,Player other,Func<object> dispatch,Func<bool> following)
        {
            const int x=65,y=85;
            Call(host,"ClearProjection");
            Call(host,"SetSameTypeReplacement",false);
            for (int i=42;i<120;i++)
            for (int j=56;j<96;j++)
            {
                Main.tile[i,j].ClearEverything();
                if (j>y) NativeToolsChecks.Tile(i,j,TileID.Dirt);
            }
            foreach (var p in new[]{owner,other,body})
            {
                p.Bottom=new Vector2((p==owner?x-2:p==other?x-5:x+5)*16,(y+1)*16);
                p.velocity=Vector2.Zero;
                p.fallStart=p.fallStart2=(int)(p.position.Y/16);
            }
            var crew=Get(context,"Companions");
            var zones=crew.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionZones",true);
            void Protect(bool value)
            {
                bool Ready() => (bool)AccessTools.Property(zones,"CanEdit").GetValue(null);
                Until(context,input,Ready);
                var draft=AccessTools.Method(zones,"BeginEdit").Invoke(null,null);
                var kind=Enum.Parse(zones.Assembly.GetType(zones.Namespace+".ZoneKind",true),"Build");
                Require((bool)Call(draft,"Paint",x,y,x+2,y,kind,!value) &&
                    (bool)AccessTools.Method(zones,"Confirm").Invoke(null,new[]{draft}),"wand build zone");
                Until(context,input,Ready);
            }
            foreach (var item in body.inventory) item.TurnToAir();
            var wood=body.inventory[10];
            var leaves=body.inventory[11];
            wood.SetDefaults(ItemID.LivingWoodWand);
            leaves.SetDefaults(ItemID.LeafWand);
            var first=body.inventory[12];
            var next=body.inventory[13];
            bool rechecked=false;
            void CheckHand()
            {
                var hand=GetOptional(actor,"TaskWorldHand");
                if (rechecked || hand==null || (bool)Get(hand,"Submitted")) return;
                bool Current() => (bool)Call(crew,"WorldHandCurrent",actor,hand);
                if (!Current()) return;
                int slot=(int)Get(hand,"AuxiliarySlot");
                var stock=body.inventory[slot];
                Require(stock==Get(hand,"Auxiliary") && stock.type==ItemID.Wood,"wand binds actual first wood");
                // Exercise the gate on a real staged hand. Restore the fixture
                // before Player.Update so only vanilla can consume the wood.
                body.inventory[slot]=stock.Clone();
                Require(!Current(),"same-count replacement cannot inherit the old selection");
                body.inventory[slot]=stock;
                stock.favorited=true;
                Require(!Current(),"a newly protected stack invalidates the selected hand");
                stock.favorited=false;
                stock.stack++;
                Require(!Current(),"a changed quantity invalidates the selected hand");
                stock.stack--;
                body.inventory[8].SetDefaults(ItemID.Wood);
                Require(!Current(),"an earlier native stack takes priority over the planned stack");
                body.inventory[8].TurnToAir();
                Require(Current(),"unchanged fixture can proceed");
                var send=AccessTools.Method(crew.GetType(),"BlueprintWorldSend");
                bool Matches(int type) => (bool)send.Invoke(null,new object[]{hand,
                    new byte[]{11,0,17,1,(byte)x,0,(byte)y,0,(byte)type,(byte)(type>>8),0}});
                Require(Matches((int)Get(hand,"CreatedTile")) && !Matches(TileID.WoodBlock),
                    "blueprint send identifies the wand output, not the consumed wood");
                rechecked=true;
            }
            void Run(string label,bool complete=false)
            {
                dispatch();
                var job=Get(actor,"TaskWork");
                int n=0;
                while (GetOptional(actor,"TaskWork")!=null && ++n<900)
                {
                    Step(context,input);
                    CheckHand();
                    body.Update(body.whoAmI);
                    other.Update(other.whoAmI);
                    CheckHand();
                }
                Require(GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null && following() &&
                    (string)Get(job,"State")==(complete?"succeeded":"partial"),"wand order settles "+label);
                if (!complete) Require(!Main.tile[x,y].active() && !Main.tile[x+1,y].active() &&
                    !Main.tile[x+2,y].active(),"no bypass "+label);
            }
            CaptureCell Cell(int dx,ushort type) => new CaptureCell { X=dx,Layers=CaptureLayer.Tile,TileType=type };
            Place(context,host,input,Asset(host,Cell(0,TileID.LivingWood),Cell(1,TileID.LivingWood),Cell(2,TileID.LeafBlock)),x,y);
            var cursor=body.inventory[58];
            body.inventory[58]=new Item(ItemID.Wood) { stack=3 };
            try { Require((int)Call(crew,"WandMaterialSlot",actor,wood)<0,"cursor cannot fund a wand"); }
            finally { body.inventory[58]=cursor; }
            Run("no wood");
            first.SetDefaults(ItemID.Wood);
            next.SetDefaults(ItemID.Wood);
            next.stack=3;
            first.favorited=true;
            Run("favorite");
            Require(first.stack==1 && next.stack==3,"never skip a protected first stack");
            first.favorited=false;
            Protect(true);
            Run("protected cells");
            Require(first.stack==1 && next.stack==3,"forbidden placement cannot debit a wand");
            Protect(false);
            Run("fixed wands",true);
            Require(rechecked && first.stack==0 && body.inventory[12].IsAir && next.stack==1 &&
                body.inventory[10]==wood && wood.type==ItemID.LivingWoodWand && wood.stack==1 &&
                body.inventory[11]==leaves && leaves.type==ItemID.LeafWand && leaves.stack==1 &&
                Main.tile[x,y].type==TileID.LivingWood && Main.tile[x+1,y].type==TileID.LivingWood &&
                Main.tile[x+2,y].type==TileID.LeafBlock,"two tools survive three exact native debits across stack replacement");
            Until(context,input,()=>Scene(host).Length==0);
            Console.WriteLine("COMPANION fixed wands: protected supply and zone, hand recheck, two tools, wood=3/3");
        }
    }
}
