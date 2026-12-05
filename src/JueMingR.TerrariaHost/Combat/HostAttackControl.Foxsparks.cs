using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    internal sealed partial class HostAttackControl
    {
        // One local hand, not a minion birth registry. The value receipt can
        // survive an Aim toggle during the same legal hold, with no solver or
        // pool lookup. Vanilla exclusively owns the channel and its four-AI clock.
        private struct FoxsparksHand
        {
            internal Player Player;
            internal Item Item;
            internal Projectile Body;
            internal int Slot,Type,Prefix,Key;
            internal long Session,Selection;
        }
        private FoxsparksHand foxsparksHand;

        private static bool FoxsparksPair(Item item,Projectile body)
        {
            return item.shoot==body.type && (body.type==ProjectileID.PalworldMinionFoxsparks && item.type==ItemID.PalworldMinionFoxsparks ||
                body.type==ProjectileID.PalworldMinionTrustyFoxsparks && item.type==ItemID.PalworldMinionTrustyFoxsparks);
        }
        internal void FoxsparksStarted(Player player,Projectile body)
        {
            if(!ReferenceEquals(player,combat.Player) || player.whoAmI!=Main.myPlayer)return;
            foxsparksHand=default(FoxsparksHand);
            // Left is the player's mapped primary-use input after UI filtering,
            // sampled before automation; the native success proves this hand began.
            if(!combat.Left || !player.active || !combat.Admitted(player) || player.altFunctionUse==2 || !body.active || body.owner!=player.whoAmI)return;
            // ItemCheck took inventory[selectedItem] before the ability call.
            // Read that hand now, not the item/slot that first summoned the fox.
            var item=player.HeldItem;
            if(item.IsAir || !FoxsparksPair(item,body))return;
            foxsparksHand=new FoxsparksHand{Player=player,Item=item,Body=body,Slot=player.selectedItem,Type=item.type,Prefix=item.prefix,
                Key=(int)body.key,Session=observation.Session,Selection=combat.Tools.SelectionIntent};
        }
        private bool FoxsparksHandCurrent()
        {
            var player=foxsparksHand.Player;var body=foxsparksHand.Body;var item=foxsparksHand.Item;
            return combat.Left && player.controlUseItem && player.channel && player.active && !player.dead && !player.ghost &&
                ReferenceEquals(player,combat.Player) && foxsparksHand.Session==observation.Session &&
                foxsparksHand.Selection==combat.Tools.SelectionIntent && player.selectedItem==foxsparksHand.Slot &&
                !player.selectedItemState.HasBufferedChange && ReferenceEquals(item,player.HeldItem) && !item.IsAir &&
                item.type==foxsparksHand.Type && item.prefix==foxsparksHand.Prefix && FoxsparksPair(item,body) &&
                body.active && body.owner==Main.myPlayer && body.owner==player.whoAmI && (int)body.key==foxsparksHand.Key && body.ai[0]>=1000f;
        }
        private CombatCursorScope BeginFoxsparksAI(Projectile body)
        {
            // AI_026 resets a lava-wet body before it can read the cursor.
            // On dry bodies only ai[0]==1000 reads it; cooldown, autonomous
            // 1097 and other minions must never enter Basic or request a future.
            if(!ReferenceEquals(body,foxsparksHand.Body) || body.aiStyle!=26 || body.ai[0]!=1000f || body.lavaWet || !observation.Options.Aim)return null;
            if(!FoxsparksHandCurrent()){foxsparksHand=default(FoxsparksHand);return null;}
            var player=foxsparksHand.Player;
            // Admitted (not just the automatic-owner exception in AimAdmitted)
            // keeps the lease tied to the currently admitted manual primary use.
            if(player.altFunctionUse==2 || !combat.Admitted(player))return null;
            HostAttackInput input;
            return combat.Attack.TryBasicInput(player,foxsparksHand.Item,body,HostAttackPhase.Projectiles,out input)?input.Begin():null;
        }
    }
}
