using System;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Continue the partially built placement with one missing material.
        // Death must retire the active order, including its click identity.
        private static void CheckWorkResume(object crew, object actor, Player body, Func<CompanionProfile> profile,
            Action open, Func<object> choice, Func<string,object> control, Func<object,object> submit,
            Action<string> click, Action tick, Action<string> finish, object window)
        {
            var standby = profile().Behavior;
            standby.Follow=false;
            Require((bool)Call(crew,"SetBehavior",profile().Id,standby),"standby before interrupted continuation");
            int selected = body.selectedItem;
            body.inventory[8].SetDefaults(ItemID.GoldBrick);
            body.inventory[8].stack=2;
            open();
            var oldStart = choice();
            Require((Guid)Get(oldStart,"Previous")!=Guid.Empty && (string)Get(control("construction-start"),"Text")=="继续搭建",
                "the latest unfinished placement replaces the previous red work");
            click("construction-start");
            var oldStop = choice();
            var oldId = (Guid)Get(oldStop,"Job");
            Call(window,"Close");
            NativeQuickItemChecks.Until(()=>{ tick(); return body.inventory[8].stack==1; });
            Require(selected!=8 && body.selectedItem==8 && GetOptional(actor,"TaskWorldHand")!=null &&
                Main.tile[42,42].active() && !Main.tile[44,42].active(),"interrupt an actual placement while its hand owns the slot");
            long generation = (long)Get(actor,"Generation");
            body.KillMe(PlayerDeathReason.ByCustomReason("isolated construction interruption"),999,0);
            Require(oldId!=Guid.Empty && body.dead && generation!=(long)Get(actor,"Generation") &&
                GetOptional(actor,"TaskWork")==null && GetOptional(actor,"TaskWorldHand")==null &&
                body.selectedItem==selected && !body.selectedItemState.HasBufferedChange && profile().Behavior.Follow,
                "death returns the real selection without stranding a local buffer and restores following from standby");
            body.respawnTimer=1;
            NativeQuickItemChecks.Until(()=>{ tick(); return !body.dead; });
            for (int i=0;i<12;i++) tick();
            Require(GetOptional(actor,"TaskWork")==null && !Main.tile[44,42].active() && submit(oldStart)!=null,
                "respawn and a previous-life click cannot restart work");
            open();
            Require((Guid)Get(choice(),"Previous")==oldId && (string)Get(control("construction-start"),"Text")=="继续搭建",
                "the renewed body can offer its last job");
            click("construction-start");
            Require((Guid)Get(choice(),"Job")!=Guid.Empty && submit(oldStop)!=null,"a new dispatch rejects the old stop");
            Call(window,"Close");
            finish("manual continuation");
            Require(Main.tile[42,42].active() && Main.tile[42,42].type==TileID.GoldBrick && body.inventory[8].IsAir &&
                Main.tile[44,42].active() && Main.tile[44,42].type==TileID.GoldBrick &&
                Main.tile[43,42].active() && Main.tile[43,42].type==TileID.Stone && body.inventory[9].stack==2,
                "continuation completes only the missing brick and never pays for finished stone twice");
            Console.WriteLine("PASS manual construction continuation through death, respawn and fresh material debit");
        }
    }
}
