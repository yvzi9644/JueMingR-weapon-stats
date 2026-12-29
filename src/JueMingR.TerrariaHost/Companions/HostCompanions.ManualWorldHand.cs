using System;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ObjectData;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal sealed class ManualWorldHand
        {
            internal int Button, Slot, Count, Type, Prefix, Previous=-1, BorrowSlot=58;
            internal bool Drop, Swap, Pressed, Explained, RightHeld;
            internal Item[] Array;
            internal Item Source;
            internal Vector2 Aim;
            internal bool Alternate => !Drop && Button==Secondary;
            internal bool InBag(Player body) => ReferenceEquals(Array,body.inventory);
            internal int Selected(Player body) => InBag(body) ? Slot : BorrowSlot;
            internal bool CanSelect(Player body) => Current && (InBag(body) || body.inventory[BorrowSlot].IsAir);
            internal bool Current => ReferenceEquals(Array[Slot],Source) && Source.type==Type &&
                Source.prefix==Prefix && Count>0 && Source.stack>=Count;
        }

        private bool IsWorldHandSource(Player body,Item[] array,int slot)
        {
            var hand=Owned(body)?.ManualHand;
            return hand!=null && hand.Slot==slot && ReferenceEquals(array,hand.Array) &&
                ReferenceEquals(array[slot],hand.Source);
        }

        private void ReleaseManualHand(Actor a)
        {
            var hand=a.ManualHand;
            if(hand==null)return;
            if(ReferenceEquals(commanding,a))commanding=null;
            if(hand.Previous>=0 && a.Body.selectedItem==hand.Selected(a.Body))
                a.Body.selectedItemState.Select(hand.Previous);
            a.ManualHand=null;
        }

        private bool StageManualHand(Actor actor,bool busy)
        {
            var hand=actor.ManualHand;
            if(hand==null)return false;
            var p=actor.Body;
            // A click cannot survive a paused frame, a rejected busy start,
            // or a different source. An already started ItemCheck still owns
            // its native release/animation until the hand becomes free.
            hand.Pressed=ReferenceEquals(actor,commanding) && commandInput.Frame==commandFrame &&
                commandInput.CanRunAutomaticActions && commandInput.CanStartActions && hand.Current &&
                itemDraft!=null && SupplyActorReady(actor) && !busy && !p.CCed && !p.cursed && !p.noItems &&
                !p.isOperatingAnotherEntity && (Main.netMode!=1 || actor.Connection!=null);
            if(hand.Previous<0)
            {
                if(!hand.Pressed || !FreeHand(p) || p.channel || !p.releaseUseItem)
                { ReleaseManualHand(actor);return false; }
                // Vanilla excludes slot 58 from alternate use. Borrow only
                // an empty actor slot for that native call, without swapping
                // an unrelated weapon, ammo stack or the human cursor.
                if(!hand.Drop && !hand.InBag(p) && hand.Button==Secondary)
                {
                    for(int i=0;i<50;i++)
                        if(p.inventory[i].IsAir && AttackSourceAvailable(actor,i)) { hand.BorrowSlot=i;break; }
                    if(hand.BorrowSlot==58)
                    {
                        ExplainManualRefusal(hand,"队友背包没有空位，无法从储存栏使用右键功能。");
                        ReleaseManualHand(actor);return false;
                    }
                }
                if(!hand.Drop && !hand.CanSelect(p)){ReleaseManualHand(actor);return false;}
                hand.Previous=p.selectedItem;
            }
            if(!hand.Pressed && FreeHand(p) && !p.channel)
            { ReleaseManualHand(actor);return false; }
            return true;
        }

        private void ApplyManualHand(Actor actor)
        {
            var hand=actor.ManualHand;
            var p=actor.Body;
            actor.Combat.ResetHand();
            SetAttackTarget(actor,null);
            actor.Aim=hand.Aim;
            actor.HasAim=true;
            if(hand.Pressed && p.itemAnimation<=0 && hand.Aim.X!=p.Center.X)
                p.ChangeDir(hand.Aim.X>p.Center.X?1:-1);
            if(hand.Drop)
            {
                // Hand over synchronously to the draft's multi-source
                // commit. Drop the real reserved total just once.
                ReleaseManualHand(actor);
                if(hand.Current && !hand.Source.favorited && TryHeldItem(out var owner,out var held) &&
                    owner==actor && !held.favorited)
                {
                    var portion=held.Clone();
                    bool unconfirmed=false;
                    ConsumeHeldItem(actor,held,portion.stack,()=>DropHeldSource(actor,hand,portion,out unconfirmed));
                    // FinishItemCommit owns the capture/sync result. Only
                    // after it returns can we publish both outcomes together.
                    if(unconfirmed)NotifyItemUnconfirmed(actor, drop: true);
                }
                return;
            }
            if(hand.InBag(p))p.selectedItemState.Select(hand.Slot);
            p.controlUseItem=hand.Pressed && hand.Button==Primary;
        }

        private bool DropHeldSource(Actor actor,ManualWorldHand hand,Item portion,out bool unconfirmed)
        {
            unconfirmed=false;
            using(var scope=CompanionHooks.Enter(actor,hand.Aim))
            {
                scope.ManualDrop=true;
                Main.mouseItem=new Item();
                try { actor.Body.DropSelectedItem(hand.Slot,ref portion); }
                catch(CompanionConnection.SendQueueFullException) when(actor.Connection?.IsRelay==false)
                { return false; }
                catch(Exception) when(scope.DropAttempted && actor.Connection?.IsRelay==true)
                {
                    // A relay may have forwarded 21 before throwing. Commit
                    // the one debit and never resubmit this press.
                    unconfirmed=true;
                    return true;
                }
                // Single player needs an actual birth. In multiplayer an
                // accepted request is a debit, not proof of a server birth.
                return scope.DropAccepted;
            }
        }

        // A hold may cross into range or into a legal area. Explain the first
        // refusal once but re-evaluate the actual aim on every native step.
        private bool ExplainManualRefusal(ManualWorldHand hand,string reason)
        {
            if(!hand.Explained) { hand.Explained=true; Result(false,reason); }
            return false;
        }

        private bool ManualTargetAllowed(Actor actor,ManualWorldHand hand)
        {
            var p=actor.Body;
            var item=hand.Source;
            // Mode changes have no primary-use destination or cost. Native
            // right-click still applies its release, cooldown and UI gates.
            if(hand.Swap)return true;
            if(item.type==ItemID.RodofDiscord || item.type==ItemID.RodOfHarmony)
                return CompanionMobilityGeometry.ManualRodDestination(p) ||
                    ExplainManualRefusal(hand,"队友无法安全传送至该位置。");
            var point=hand.Aim.ToTileCoordinates();
            if (!WorldGen.InWorld(point.X,point.Y,1))return false;
            var teleport=ItemTeleportKind(item.type);
            if(teleport!=ChatItemTeleport.None && !ZoneItemDestination(p,teleport))
                return ExplainManualRefusal(hand,"无法确认队友传送落点符合禁区规则。");
            Item ammo=item.useAmmo>0?AttackAmmoSnapshot.Source(p,item):null;
            if(ammo!=null && !AttackSourceAvailable(actor,Array.IndexOf(p.inventory,ammo)))
                return ExplainManualRefusal(hand,"队友的弹药正在被占用。");
            if(TerrainShotRestricted(item,ammo))
                return ExplainManualRefusal(hand,"当前拆建限制不允许使用这件物品。");
            bool place=IsManualPlacement(item) || hand.Button==Secondary && ItemID.Sets.PlaceTileOnAltUse[item.type];
            bool mine=item.pick>0 || item.axe>0 || item.hammer>0;
            if(!place && !mine && !NeedsManualWorldPoint(item))return true;
            if(!CompanionNativeContact.Loaded(point.X,point.Y))
                return ExplainManualRefusal(hand,"目标位置尚未加载。");
            var tile=Main.tile[point.X,point.Y];
            bool extract=tile.active() && (tile.type==TileID.Extractinator || tile.type==TileID.ChlorophyteExtractinator) &&
                (ItemID.Sets.ExtractinatorMode[item.type]>=0 || tile.type==TileID.ChlorophyteExtractinator &&
                    ItemTrader.ChlorophyteExtractinator.TryGetTradeOption(item,out var trade) && hand.Count>=trade.TakingItemStack);
            bool actuate=item.type==ItemID.ActuationRod;
            if(!extract && !actuate && !place && !mine && (item.fishingPole>0 || item.shoot>0 || item.makeNPC>0))return true;
            if(!ActorTileReachReady(p) || !p.IsInTileInteractionRange(point.X,point.Y,ActorTileReach(p),item.tileBoost+p.blockRange))
                return ExplainManualRefusal(hand,"队友够不到这里。");
            // An ore or silt stack is a building material in open space but
            // feeds a matching machine before vanilla tries tile placement.
            if(extract || actuate)
                return WorldActionPermitted(point,extract?"extract":"actuate",null) ||
                    ExplainManualRefusal(hand,"这里禁止队友交互。");
            Rectangle? bounds=null;
            if(item.createTile>=0)
            {
                var data=TileObjectData.GetTileData(item.createTile,item.placeStyle);
                if(data!=null) bounds=new Rectangle(point.X-data.Origin.X,point.Y-data.Origin.Y,data.Width,data.Height);
            }
            if(!WorldActionPermitted(point,mine?"mine":"place_tile",bounds))
                return ExplainManualRefusal(hand,CompanionZones.Current.ForbidBuild ?
                    "已禁止队友拆建，可在禁区设置中调整。" : "这里禁止队友拆建。");
            return true;
        }

        // Only this synchronous native call may see a split portion or the
        // actor's otherwise empty mouse slot. A main-inventory whole stack
        // stays where it is. The real owner cursor is outside this scope.
        internal sealed class ManualUse
        {
            internal ManualWorldHand Hand;
            internal Item Before, PreviousSlot;
            internal bool Block, RightRelease, MouseLeft, MouseRight, Interface, Place;
            internal int Selected;
        }

        internal void BeginManualUse(Actor actor,CompanionHooks.Scope scope,int previous)
        {
            var p=actor.Body;
            var hand=actor.ManualHand;
            var use=scope.Manual=new ManualUse { Hand=hand, Selected=previous, Block=Main.blockMouse,
                RightRelease=Main.mouseRightRelease, MouseLeft=Main.mouseLeft, MouseRight=Main.mouseRight,
                Interface=p.mouseInterface };
            Main.mouseItem=new Item();
            bool current=hand.CanSelect(p) && p.selectedItem==hand.Selected(p);
            bool press=current && hand.Pressed && ManualTargetAllowed(actor,hand);
            use.Place=press;
            p.controlUseItem=Main.mouseLeft=press && hand.Button==Primary;
            p.controlUseTile=Main.mouseRight=press && hand.Button==Secondary;
            if(!current)return;
            int selected=hand.Selected(p);
            var item=hand.Source;
            if(hand.Swap || item.consumable || !hand.InBag(p) || item.maxStack>1)use.Before=item.Clone();
            if(hand.Count<item.stack)
            {
                item=item.Clone();
                item.stack=hand.Count;
                hand.Source.stack-=hand.Count;
            }
            if(!hand.InBag(p))
            {
                use.PreviousSlot=p.inventory[selected];
                if(ReferenceEquals(item,hand.Source))hand.Array[hand.Slot]=use.PreviousSlot;
                p.inventory[selected]=item;
                if(selected==58)Main.mouseItem=item.Clone();
            }
            else p.inventory[selected]=item;
            if(hand.Alternate)
            {
                Main.mouseRightRelease=p.controlUseTile && !hand.RightHeld;
                hand.RightHeld|=p.controlUseTile;
                p.ItemCheck_ManageRightClickFeatures();
            }
        }

        internal void FinishManualUse(Actor actor,ManualUse use)
        {
            var hand=use.Hand;
            var p=actor.Body;
            Main.blockMouse=use.Block;
            Main.mouseRightRelease=use.RightRelease;
            Main.mouseLeft=use.MouseLeft;
            Main.mouseRight=use.MouseRight;
            p.mouseInterface=use.Interface;
            p.controlUseTile=false;
            if(p.selectedItem!=use.Selected)p.selectedItemState.Select(use.Selected);
            if(use.Before==null)return;
            var result=p.inventory[hand.Selected(p)];
            Item product=null;
            if(use.PreviousSlot!=null)p.inventory[hand.Selected(p)]=use.PreviousSlot;
            if(use.Before.stack>hand.Count)
            {
                // Only the real unused part can rejoin the untouched stack.
                // Do not refill from the old before-image after native use.
                if(!result.IsAir && result.type==hand.Type)hand.Source.stack+=result.stack;
                else if(!result.IsAir)product=result;
                hand.Array[hand.Slot]=hand.Source;
            }
            else hand.Array[hand.Slot]=result;
            var after=hand.Array[hand.Slot];
            int debit=hand.Swap ? 0 : after.type==hand.Type?Math.Max(0,use.Before.stack-Math.Max(0,after.stack)):hand.Count;
            if(debit!=0 || !ReferenceEquals(after,hand.Source) || after.IsNetStateDifferent(use.Before))
            {
                hand.Count-=debit;
                HeldSourceUsed(actor,hand.Array,hand.Slot,use.Before,debit);
            }
            // A single reserved bucket can become another item in the
            // temporarily empty selected slot. Its untouched siblings keep
            // the source slot. Route the actual product exactly as vanilla
            // does when that selected slot is still occupied.
            if(product!=null)
                using(CompanionHooks.Enter(actor,hand.Aim,true))
                    p.GetOrDropItem(product,GetItemSettings.ItemCreatedFromItemUsage);
        }
    }
}
