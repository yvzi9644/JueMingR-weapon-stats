using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Recovery;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // The human never owns these offers. Keep the exact sold stacks separate
        // (including prefixes) and retire them when this shop closes or reopens.
        internal sealed class Buyback
        {
            internal Actor Seller;
            internal long Generation, Price;
            internal Item Stock;
        }

        private readonly List<Buyback> buybacks = new List<Buyback>();
        private NPC shopNpc;
        private int shopPage, shopGeneration;
        private Item shopFirst;
        internal long BuybackRevision { get; private set; }
        internal IEnumerable<Buyback> Buybacks(Guid id) =>
            buybacks.Where(b => b.Seller.Profile.Id == id && b.Seller.Generation == b.Generation);

        private NPC OpenService()
        {
            if (!Main.playerInventory || owner == null || owner.talkNPC < 0 || owner.talkNPC >= Main.maxNPCs ||
                owner.chest != -1 || Main.InGuideCraftMenu || !ReferenceEquals(Main.LocalPlayer,owner)) return null;
            var npc = Main.npc[owner.talkNPC];
            return npc?.active == true && npc.isLikeATownNPC && !npc.CurrentlyShimmerTransparent() &&
                npc.whoAmI == owner.talkNPC ? npc : null;
        }

        private bool CanTrade(Actor actor, NPC npc)
        {
            if (npc == null || OpenService() != npc || !ItemOwnerCurrent() || !ItemActorCurrent(actor.Profile.Id,actor) ||
                !ShopBuyerReady(actor) || !ActorTileReachReady(actor.Body)) return false;
            var observed = TaskNpcTable?[npc.whoAmI];
            if (!TaskNpcObserved(observed) || observed.type != npc.type || observed.generation != npc.generation)
                return false;
            // Shop 20 alone uses isLikeATownNPC without townNPC. Vanilla
            // ShopHelper skips housing for both travelling merchants.
            if (npc.type == NPCID.SkeletonMerchant)
                return SkeletonReach(owner,npc,TileReachCheckSettings.Simple) &&
                    SkeletonReach(actor.Body,observed,ActorTileReach(actor.Body));
            return NearbyServiceTarget.Eligible(owner,npc,npc.type,allowMouseInterface:true) &&
                AtServiceNpc(actor,observed) && (npc.type == NPCID.TravellingMerchant || NurseHousingKnown(observed));
        }

        private static bool SkeletonReach(Player player,NPC npc,TileReachCheckSettings reach) =>
            !npc.CurrentlyShimmerTransparent() && !player.stinky && !player.dead &&
            player.ownedProjectileCounts[651] == 0 && !player.tileInteractionHappened &&
            reach.GetWorldRegion(player).Intersects(new Rectangle((int)(npc.position.X+npc.netOffset.X),
                (int)(npc.position.Y+npc.netOffset.Y),npc.width,npc.height));

        private static Item[] ShopItems => Main.npcShop > 0 && Main.npcShop < Main.instance.shop.Length ?
            Main.instance.shop[Main.npcShop]?.item : null;

        private void MaintainServices(bool closing = false)
        {
            if (shopNpc != null && (closing || OpenService() != shopNpc || shopGeneration != shopNpc.generation ||
                Main.npcShop != shopPage || ShopItems?[0] != shopFirst))
            {
                buybacks.Clear();
                shopNpc = null;
                shopFirst = null;
                BuybackRevision++;
            }
            if (forgeActor != null && (closing || !ForgeOpen())) ReleaseForge();
        }

        internal bool ManualServiceSlot(int context, int slot, bool right)
        {
            if (right || !Main.mouseLeftRelease) return false;
            Main.mouseLeftRelease = false;
            MaintainServices();
            if (context == 5 && ReforgeSlotOccupied) { ReleaseForge(); return true; }
            if (!TryHeldItem(out var actor,out var item) || HeldSlotOccupied) return false;
            var npc = OpenService();
            if (!CanTrade(actor,npc)) return Result(false,"请让队友靠近当前商人，等双方都能交易。");
            if (context == 5) return BindForge(actor,item,npc);
            var slots = ShopItems;
            if (context != 15 || Main.InReforgeMenu || slots == null || slot < 0 || slot >= slots.Length ||
                !slots[slot].IsAir || !ServiceShopPages(npc).Contains(Main.npcShop)) return Result(false,"请点商店空格出售。");
            if (item.IsACoin || item.shopSpecialCurrency != -1 || item.favorited || item.value < 0)
                return Result(false,"不能出售钱币、收藏物品或特殊货币商品。");
            if (!RefreshActorEnvironment(actor)) return Result(false,"队友的商店报价尚未就绪。");

            var offer = new Buyback { Seller=actor, Generation=actor.Generation, Stock=item.Clone() };
            offer.Stock.favorited = false;
            offer.Stock.buyOnce = true;
            itemDraft.Consume(item.stack);
            ItemGestureRevision++;
            bool committed = CommitHeldItems(actor,"已出售，可在队友背包下方回购。",beforeChanges: changes =>
            {
                if (!PlanSale(actor,npc,item,offer,changes) || !CanTrade(actor,npc) || !itemDraft.Validate() ||
                    slots != ShopItems || !slots[slot].IsAir) return false;
                shopNpc = npc;
                shopGeneration = npc.generation;
                shopFirst = slots[0]; // SetupShop replaces every slot, even on reopening the same page.
                shopPage = Main.npcShop;
                buybacks.Add(offer);
                BuybackRevision++;
                return true;
            });
            if (committed) Main.stackSplit = 9999;
            return committed;
        }

        // Project the debited sources before SellItem so even a previously
        // full pack can receive change in the exact slot it has just freed.
        private bool PlanSale(Actor actor, NPC npc, Item item, Buyback offer, List<CompanionItemChange> changes)
        {
            var body = actor.Body;
            var original = body.inventory;
            var projected = original.Select(i => i.Clone()).ToArray();
            foreach (var change in changes)
                if (change.Array == original) projected[change.Slot] = change.After.Clone();
            var previous = body.currentShoppingSettings;
            var human = Main.shopSellbackHelper;
            long payout;
            using (CompanionHooks.Enter(actor,actor.Aim))
            try
            {
                body.currentShoppingSettings = NurseShoppingSettings(actor,Main.npc[npc.whoAmI]);
                Main.shopSellbackHelper = new ItemShopSellbackHelper();
                body.inventory = projected;
                body.GetItemExpectedPrice(item,out long sale,out _);
                body.GetItemExpectedPrice(offer.Stock,out _,out long unit);
                payout = sale > 0 ? Math.Max(1,sale/5) * item.stack : 0;
                offer.Price = unit * item.stack;
                if (!body.SellItem(item) && item.value != 0) return false;
            }
            finally
            {
                body.inventory = original;
                body.currentShoppingSettings = previous;
                Main.shopSellbackHelper = human;
            }

            long received = 0;
            for (int slot=0;slot<58;slot++)
            {
                var source = changes.Find(c => c.Array == original && c.Slot == slot);
                var before = source?.After ?? original[slot];
                var after = projected[slot];
                if (!after.IsNetStateDifferent(before)) continue;
                if (slot >= 54 || !before.IsACoin && !before.IsAir || !after.IsACoin && !after.IsAir ||
                    source == null && !SupplyAdmitted(actor,original,0,slot)) return false;
                received += ServiceCopper(after) - ServiceCopper(before);
                if (source != null) source.After = after;
                else changes.Add(new CompanionItemChange { Area=CompanionInventoryArea.Inventory, Array=original,
                    Slot=slot, Before=original[slot], After=after });
            }
            return received == payout;
        }

        internal bool BuyBack(Guid id, Buyback offer, long revision)
        {
            MaintainServices();
            var actor = offer.Seller;
            if (revision != BuybackRevision || !buybacks.Contains(offer) || id != actor.Profile.Id ||
                actor.Generation != offer.Generation || HasItemGesture || Main.mouseItem?.IsAir != true ||
                !CanTrade(actor,shopNpc) || !ServiceShopPages(shopNpc).Contains(shopPage) || !RefreshActorEnvironment(actor))
                return Result(false,"请空手操作，并确认队友能在当前商店交易。");
            var body = actor.Body;
            var previous = body.currentShoppingSettings;
            long price;
            using (CompanionHooks.Enter(actor,actor.Aim))
            try
            {
                body.currentShoppingSettings = NurseShoppingSettings(actor,Main.npc[shopNpc.whoAmI]);
                body.GetItemExpectedPrice(offer.Stock,out _,out long unit);
                price = unit * offer.Stock.stack;
            }
            finally { body.currentShoppingSettings = previous; }
            if (price != offer.Price)
            {
                offer.Price = price;
                BuybackRevision++;
                return Result(false,"回购价已变化，请核对后再点。");
            }
            var item = offer.Stock.Clone();
            item.buyOnce = false;
            var wallet = PrepareServiceDebit(actor,price);
            if (wallet == null || !PlanBoughtItems(actor,item,item.stack,wallet,out var writes) ||
                !wallet.Current() || !CanTrade(actor,shopNpc))
                return Result(false,"队友钱币不足或背包没有可用位置。");
            // Payment, stock retirement and delivery are one synchronous action.
            buybacks.Remove(offer);
            BuybackRevision++;
            wallet.Apply();
            foreach (var write in writes) body.inventory[write.Key] = write.Value;
            PublishServiceWallet(actor,wallet);
            foreach (var write in writes) PublishServiceInventory(actor,write.Key);
            return wallet.Debited() ? Result(true,"已回购到队友背包。") : Result(false,"已交付物品，扣款结果待核对。");
        }
    }
}
