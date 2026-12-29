using JueMingR.TerrariaHost.Input;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // Native slots consume Main.mouseLeft/Right in Draw. World controls
        // use Triggers earlier in Update. Keep the initiating destination for
        // the physical hold even after the draft empties or the window closes.
        private const int Primary = 1, Secondary = 2, Discard = 4;
        private int worldPress, slotPress;
        private Actor commanding;
        private HostInputState commandInput;
        private long commandFrame;
        private bool openingContainer;

        internal bool CanClaimNativeSlot(bool right) =>
            (worldPress & (right ? Secondary : Primary)) == 0;
        internal void ClaimNativeSlot(bool right) => slotPress |= right ? Secondary : Primary;
        internal bool OpeningHeldContainer(Player p) => openingContainer && ReferenceEquals(owner,p) &&
            commandInput != null && commandInput.Frame == commandFrame;

        private bool ContainerAt(Vector2 cursor)
        {
            if(ContainerTile(cursor.ToTileCoordinates()) ||
                Main.SmartInteractShowingGenuine && Main.SmartInteractNPC==-1 && Main.SmartInteractProj==-1 &&
                ContainerTile(new Point(Main.SmartInteractX,Main.SmartInteractY)))return true;
            // The native bank portals are handled later in Draw. Only a
            // fresh right press with a carried stack needs this lookup.
            var pixel=cursor.ToPoint();
            for(int i=0;i<Main.maxProjectiles;i++)
            {
                var portal=Main.projectile[i];
                if(portal?.active==true && portal.TryGetContainerIndex(out _) &&
                    (portal.Hitbox.Contains(pixel) || portal.whoAmI==Main.SmartInteractProj) &&
                    owner.IsProjectileInteractableAndInInteractionRange(portal,owner.Center))return true;
            }
            return false;
        }

        private static bool ContainerTile(Point pt)
        {
            if (!WorldGen.InWorld(pt.X,pt.Y,1) || Main.tile == null) return true;
            var tile=Main.tile[pt.X,pt.Y];
            if (tile == null) return true;
            if (!tile.active()) return false;
            return WorldGen.IsAContainer(tile) || tile.type == TileID.PiggyBank || tile.type == TileID.Safes ||
                tile.type == TileID.DefendersForge || tile.type == TileID.VoidVault;
        }

        internal void RouteHeldInput(HostInputState input,bool worldAvailable)
        {
            if (itemDraft == null && (worldPress | slotPress) == 0 && commanding == null && !openingContainer) return;
            openingContainer=false;
            var keys=PlayerInput.Triggers;
            bool left=keys.Current.MouseLeft, right=keys.Current.MouseRight, drop=keys.Current.Throw;
            int down=(left?Primary:0) | (right?Secondary:0) | (drop?Discard:0);
            bool active=worldAvailable && input.CanStartActions && !Main.gamePaused && !Main.blockInput &&
                !Main.drawingPlayerChat && !Main.editChest && !Main.editSign && !PlayerInput.WritingText &&
                Main.CurrentInputTextTakerOverride == null && owner!=null && !owner.dead &&
                Main.mouseItem?.IsAir == true && !HeldSlotOccupied && HasItemGesture;
            int held=worldPress | slotPress;
            if (input.SampleFocused)
            {
                int retained=down | (input.RawMouseLeft?Primary:0) | (input.RawMouseRight?Secondary:0);
                worldPress &= retained;
                slotPress &= retained;
            }
            int fresh=down & ~held;
            bool native=active && (owner.mouseInterface || down!=0 && input.NativeSlotAtPointer());
            if (active && fresh!=0)
            {
                if (native) slotPress |= fresh & (Primary | Secondary);
                else worldPress |= fresh;
                if (drop) worldPress |= Discard;
            }
            bool world=active && !native && !Main.blockMouse && !Main.mapFullscreen;
            if (world && (fresh & Secondary)!=0 && ContainerAt(Main.MouseWorld))
            {
                // Let vanilla handle its own keys/range, even for a locked
                // or unreachable chest. Suppress the unrelated alt-use path.
                openingContainer=true;
            }
            if ((worldPress & Primary)!=0 || (slotPress & Primary)!=0)
            {
                keys.Current.MouseLeft=keys.JustPressed.MouseLeft=false;
                if ((worldPress & Primary)!=0) Main.mouseLeft=false;
            }
            if (!openingContainer && ((worldPress | slotPress) & Secondary)!=0)
            {
                keys.Current.MouseRight=keys.JustPressed.MouseRight=false;
                if ((worldPress & Secondary)!=0) Main.mouseRight=false;
            }
            if ((worldPress & Discard)!=0) keys.Current.Throw=keys.JustPressed.Throw=false;

            commandInput=input;
            commandFrame=input.Frame;
            var previous=commanding;
            commanding=null;
            if (!world || openingContainer || (worldPress & down)==0 || Main.npcShop!=0 ||
                owner.talkNPC>=0 || owner.sign>=0 || !TryHeldSource(out var actor,out _,out var array,out int slot,out int count)) return;
            var hand=actor.ManualHand;
            if (hand != null)
            {
                if (!ReferenceEquals(previous,actor) || !ReferenceEquals(array,hand.Array) || slot!=hand.Slot ||
                    !ReferenceEquals(hand.Source,array[slot]) || (down & hand.Button)==0 || hand.Drop) return;
            }
            else
            {
                int start=fresh & worldPress;
                if (start==0) return;
                int button=(start & Discard)!=0 ? Discard : (start & Primary)!=0 ? Primary : Secondary;
                var source=array[slot];
                // Capricorn vanity pieces only swap via ItemSlot. The rest
                // of the native swap set goes through ManageRightClickFeatures,
                // independently of primary useStyle.
                bool swap=button==Secondary && ItemID.Sets.HasItemSwap[source.type] &&
                    source.type!=ItemID.CapricornLegs && source.type!=ItemID.CapricornTail;
                bool discard=button==Discard || button==Secondary && !swap && !SecondaryUse(source);
                if (discard && (source.favorited || button==Secondary && (owner.noThrow>0 || actor.Body.noThrow>0))) return;
                if (swap ? source.stack!=1 : !discard && source.useStyle==0) return;
                actor.ManualHand=hand=new ManualWorldHand
                {
                    Button=button, Drop=discard, Swap=swap, Array=array, Slot=slot, Source=source,
                    Type=source.type, Prefix=source.prefix
                };
            }
            commanding=actor;
            hand.Aim=Main.MouseWorld;
            hand.Count=count;
        }

        // The explicit Throw action always drops. For a right press the
        // native alternate wins only for items with a genuine secondary use.
        private static bool SecondaryUse(Item item) =>
            ItemID.Sets.ItemsThatAllowRepeatedRightClick[item.type] || item.type==4673 || item.type==5667 ||
            item.type==6174 || item.type==3823 || item.type==4760 || ItemID.Sets.PlaceTileOnAltUse[item.type] ||
            item.shoot>0 && (ProjectileID.Sets.TurretFeature[item.shoot] || ProjectileID.Sets.MinionTargetingFeature[item.shoot] ||
                ItemID.Sets.IsAKite[item.type] && item.holdStyle==1);
    }
}
