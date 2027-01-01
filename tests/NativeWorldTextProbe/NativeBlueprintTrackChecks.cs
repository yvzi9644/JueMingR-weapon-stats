using System;
using JueMingR.Features.Blueprint;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private static void TrackKinds(object context, object host, object tools, object input)
        {
            foreach (int frame in new[] {31, 30, 20})
            {
                Player p=Reset(context,host,tools,input);
                bool replace=frame==20;
                p.inventory[12].SetDefaults(ItemID.WoodenHammer);
                p.inventory[13].SetDefaults(replace?ItemID.PressureTrack:ItemID.BoosterTrack);
                p.inventory[13].stack=4;
                if (replace) Require(WorldGen.PlaceTile(44,42,TileID.MinecartTrack,true,true,p.whoAmI,0),
                    "ordinary body in front of the pressure rail target");
                Place(context,host,input,Asset(host,new CaptureCell { Layers=CaptureLayer.Tile,
                    TileType=TileID.MinecartTrack, FrameX=(short)frame, FrameY=-1 }),44,42);
                // A lone booster has no alternative hammer state. Face away
                // from its desired orientation when starting each placement.
                p.direction=frame==31?1:-1;
                Call(host,"SetRemoveConflicts",false);
                try
                {
                    SetAutomatic(host,input,true);
                    if (replace)
                    {
                        for(int i=0;i<80;i++)Step(context,input);
                        Require(Main.tile[44,42].active() && Main.tile[44,42].frameX==0 && p.inventory[13].stack==4 &&
                            Scene(host).Length==1,"different rail body protected when demolition is off");
                        Call(host,"SetRemoveConflicts",true);
                    }
                    Until(context,input,()=>Scene(host).Length==0);
                    var t=Main.tile[44,42];
                    Require(t.active() && t.type==TileID.MinecartTrack && t.frameX==frame && t.frameY==-1 &&
                        p.inventory[13].stack==3,"one actual rail with the requested kind and direction");
                    Console.WriteLine($"BLUEPRINT rail frame={frame} replacement={replace} stock={p.inventory[13].stack}");
                }
                finally { SetAutomatic(host,input,false); Call(host,"SetRemoveConflicts",false); }
            }
        }
    }
}
