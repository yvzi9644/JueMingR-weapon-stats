using System;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private Actor forgeActor;
        private NPC forgeNpc;
        private byte forgeGeneration;
        private long forgeOwnerShare, forgePaid, forgeOwnerPaid;
        private bool forgeDirty;
        internal long ForgePrice { get; private set; }
        internal string ForgeLabel { get; private set; }
        internal string ForgeTotal { get; private set; }
        internal Item ForgeItem => ForgeOpen() ? itemDraft.Cursor : null;

        private bool ForgeOpen() => ReforgeSlotOccupied && itemDraft != null && Main.InReforgeMenu &&
            Main.npcShop == 0 && Main.reforgeItem?.IsAir == true && forgeNpc != null &&
            forgeNpc == OpenService() && forgeNpc.generation == forgeGeneration && forgeNpc.type == NPCID.GoblinTinkerer &&
            forgeActor?.Body == itemDraft.Companion && forgeActor.Generation == itemDraft.Generation;

        private bool BindForge(Actor actor, Item item, NPC npc)
        {
            if (!Main.InReforgeMenu || Main.npcShop != 0 || npc.type != NPCID.GoblinTinkerer ||
                Main.reforgeItem?.IsAir != true || !item.CanHavePrefixes() || !CanReplaceHeldItem(actor,item))
                return Result(false,"请拿起完整的可重铽物品，放入空重铸框。");
            forgeActor = actor;
            forgeNpc = npc;
            forgeGeneration = npc.generation;
            ReforgeSlotOccupied = true;
            forgePaid = forgeOwnerPaid = 0;
            if (ReadForgeQuote(item,out long price,out long balance))
            {
                PresentForge(item,price,balance);
                return true;
            }
            ReleaseForge();
            return Result(false,"队友的重铸报价尚未就绪。");
        }

        private void ReleaseForge()
        {
            SaveForgeResult();
            ReforgeSlotOccupied = false;
            forgeActor = null;
            forgeNpc = null;
            ForgeLabel = ForgeTotal = null;
        }

        // Each roll updates live slots and network state. Capture once at
        // release/target/exit, never serialize a profile per repeated roll.
        internal void SaveForgeResult()
        {
            if (!forgeDirty || forgeActor == null) return;
            forgeDirty = false;
            if (!ItemActorCurrent(forgeActor.Profile.Id,forgeActor)) return;
            pendingItemCaptures.Add(forgeActor.Profile.Id);
            try { CaptureActorState(forgeActor); pendingItemCaptures.Remove(forgeActor.Profile.Id); }
            catch (Exception) { Feedback = "已重铸，队友保存失败，请重试保存。"; }
        }

        private bool ReadForgeQuote(Item item, out long price, out long balance)
        {
            price = balance = 0;
            if (!ForgeOpen() || !CanReplaceHeldItem(forgeActor,item) || !CanTrade(forgeActor,forgeNpc) ||
                !RefreshActorEnvironment(forgeActor)) return false;
            var body = forgeActor.Body;
            var previous = body.currentShoppingSettings;
            using (CompanionHooks.Enter(forgeActor,forgeActor.Aim))
            try
            {
                body.currentShoppingSettings = NurseShoppingSettings(forgeActor,Main.npc[forgeNpc.whoAmI]);
                price = CurrentReforgeQuote(body,item);
                return price >= 0 && CompanionNurseWallet.TryBalance(body,out balance);
            }
            finally { body.currentShoppingSettings = previous; }
        }

        private void PresentForge(Item item, long price, long balance)
        {
            ForgePrice = price;
            forgeOwnerShare = Math.Max(0,price-balance);
            ForgeLabel = forgeActor.Body.name+" · "+item.AffixName()+"   "+price+" 铜币，你补 "+forgeOwnerShare;
            ForgeTotal = "累计 "+forgePaid+" 铜币，队友付 "+(forgePaid-forgeOwnerPaid)+"，你付 "+forgeOwnerPaid;
        }

        // This entry is exclusively for a human click/hold on the projected
        // hammer. Task transactions retain their own budget and sole debtor.
        internal bool RollHeldForge(Item item, out bool best)
        {
            best = false;
            if (!ReadForgeQuote(item,out long cost,out long balance))
                return Result(false,"请核对队友物品和哥布林工匠的位置。");
            long share = Math.Min(cost,balance);
            if (cost != ForgePrice || cost-share != forgeOwnerShare)
            {
                PresentForge(item,cost,balance);
                return Result(false,"重铸费用或补差已变化，请核对后再次按下。");
            }
            var actor = forgeActor;
            var first = CompanionNurseWallet.Prepare(actor.Body,balance,share);
            CompanionNurseWallet second = null;
            if (forgeOwnerShare > 0 && (!CompanionNurseWallet.TryBalance(owner,out long funds) ||
                (second = CompanionNurseWallet.Prepare(owner,funds,forgeOwnerShare)) == null) || first == null)
                return Result(false,"钱币不足或无法找零，本次没有扣款。");
            foreach (var write in first.Writes)
                if (!SupplyAdmitted(actor,write.Items,write.Account,write.Slot))
                    return Result(false,"队友的钱币或找零位置正在使用。");
            var lease = OwnerOperations;
            long token = 0, generation = lease?.Session ?? 0;
            if (second != null)
            {
                foreach (var write in second.Writes)
                    if (lease == null || itemDraft.DependsOn(write.Items,write.Slot) || write.Before == Main.mouseItem ||
                        write.Account == 0 && CompanionItemRules.Blocked(owner,CompanionInventoryArea.Inventory,write.Slot,lease) ||
                        OwnerItems?.CompanionPaymentSlotProtected(owner,write.Items,write.Slot) == true)
                        return Result(false,"你的钱币或找零位置正在使用。");
                token = lease.NewUseToken();
                if (!lease.TryBeginProcessing(generation,second.Slots,token)) return Result(false,"当前不能补差。");
            }
            bool paid = false;
            try
            {
                // Roll on a copy. Only after slot validation succeeds may the
                // two prepared wallets and replacement become visible together.
                var next = item.Clone();
                using (CompanionHooks.Enter(actor,actor.Aim))
                {
                    next.ResetPrefix();
                    if (!next.Prefix(-2,out best)) return Result(false,"原版未接受重铸，没有扣款。");
                }
                bool success = ReplaceHeldItem(actor,item,next,() =>
                {
                    if (!ForgeOpen() || !CanTrade(actor,forgeNpc) || !first.Current() || second != null && !second.Current())
                        return false;
                    first.Apply();
                    second?.Apply();
                    paid = forgeDirty = true;
                    forgePaid += cost;
                    forgeOwnerPaid += cost-share;
                    return true;
                },deferCapture:true);
                if (!success) return false;
                if (!first.Debited() || second != null && !second.Debited())
                    return Result(false,"重铸已提交，双方扣款结果未确认。");
                if (!ReadForgeQuote(ForgeItem,out long nextPrice,out long remaining))
                    return Result(false,"已重铸，下一次报价尚未确认。");
                PresentForge(ForgeItem,nextPrice,remaining);
                return true;
            }
            catch (Exception)
            {
                return Result(false,paid ? "重铸已扣款，请核对词缀和双方钱包。" : "重铸中断，没有扣款。");
            }
            finally
            {
                if (token != 0) lease.EndProcessing(generation,second.Slots,token);
                if (paid)
                {
                    PublishServiceWallet(actor,first);
                    if (second != null)
                        foreach (var write in second.Writes)
                        {
                            if (Main.netMode == 1) QueueItemSync(owner,null,SupplyNetworkBases[write.Account]+write.Slot);
                            try { OwnerItems?.NotifyManualItemReplacement(owner,write.Items,write.Slot,write.Before,write.After); }
                            catch (Exception) { Feedback = "重铸已扣款，钱币状态通知失败。"; }
                        }
                }
            }
        }
    }
}
