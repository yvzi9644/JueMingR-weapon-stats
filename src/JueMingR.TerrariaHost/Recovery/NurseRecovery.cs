using System;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using JueMingR.TerrariaHost.Npcs;

namespace JueMingR.TerrariaHost.Recovery
{
    internal sealed class NurseRecovery
    {
        private readonly HostRecovery host;
        internal readonly NearbyServiceTarget Target;
        private readonly ShopHelper pricing=new ShopHelper();
        private readonly NursePayment payment;
        private long token,settingsRevision;
        private bool unsettledNeed,refused,zeroPrice,openFailed,paid;
        private int expectedCost,payCalls;
        internal bool Executing {get;private set;}
#if DEBUG
        internal long Quotes,BalanceReads,NativeCalls;
        internal Exception LastFailure;
#endif
        internal NurseRecovery(HostRecovery host,NativeNpcObservation npcs){this.host=host;Target=new NearbyServiceTarget(npcs,18,()=>host.CanMouseInterface?.Invoke()??!host.Input.IsFocused);payment=new NursePayment(host);}
        internal void Reset(){unsettledNeed=false;Rearm();Target.Reset();}
        internal void Rearm(){refused=zeroPrice=openFailed=false;}
        internal static bool Need(Player p)
        {if(p.statLife<p.statLifeMax2)return true;for(int i=0;i<Player.maxBuffs;i++){int b=p.buffType[i];if(b>0 && b<BuffID.Count && p.buffTime[i]>60 && Main.debuff[b] && !BuffID.Sets.NurseCannotRemoveDebuff[b])return true;}return false;}
        internal void ObserveRecovery()
        {
            // A manual treatment can finish while its dialog still excludes
            // automation. Only a pending result or refusal needs this check.
            if(Executing || !(unsettledNeed || refused || zeroPrice || openFailed))return;
            Player p=host.Player;
            if(host.Items.World.OwnsSessionPlayer(p) && !Need(p)){unsettledNeed=false;Rearm();}
        }
        private int Quote(Player p,ShoppingSettings quote)
        {
            var previous=p.currentShoppingSettings;
            long version=host.Dialog.Changes;
            try{p.currentShoppingSettings=quote;return Main.GetNurseHealCost();}
            finally
            {
                // Never overwrite a newer manual conversation or shopping context.
                if(version==host.Dialog.Changes && p.currentShoppingSettings.PriceAdjustment==quote.PriceAdjustment &&
                    ReferenceEquals(p.currentShoppingSettings.HappinessReport,quote.HappinessReport))
                    p.currentShoppingSettings=previous;
            }
        }
        private bool CanPay(Player p,NPC target,out bool lease)
        {
            lease=false;
#if DEBUG
            BalanceReads++;
#endif
            if(!payment.Balance(p,out long funds)){host.Report("护士费用或余额无法确认，未执行治疗。");return false;}
            // GetNurseHealCost applies progression, difficulty and discounts
            // before a final float multiplier. Use native bounds to avoid a
            // resident scan and happiness strings for obvious misses/hits.
            // Only the real dialog quote below can authorize a debit.
            int basis=Quote(p,ShoppingSettings.NotInShop);
            if(basis<0){host.Report("护士费用或余额无法确认，未执行治疗。");return false;}
            int minimum=(int)(basis*ShopHelper.LowestPossiblePriceMultiplier);
            if(funds<minimum)return false;
            if(!refused && minimum>0 && funds>=(int)(basis*ShopHelper.HighestPossiblePriceMultiplier))
            {lease=true;return true;}
            int cost=0;
            if(basis>0)
            {
#if DEBUG
                Quotes++;
#endif
                cost=Quote(p,pricing.GetShoppingSettings(p,target));
            }
            if(cost<0 || cost>funds || cost==0 && zeroPrice)return false;
            if(refused && cost==expectedCost && payment.SameChangeOptions(p))return false;
            lease=cost>0;
            return true;
        }
        internal void Update(Player p)
        {
            // Closing the dialog or editing settings cannot charge for the
            // same need twice. A later need is independent after recovery.
            if(Executing || !host.Items.World.OwnsSessionPlayer(p))return;
            if(!Need(p)){unsettledNeed=false;Rearm();return;}
            if(unsettledNeed)return;
            if((refused || openFailed) && !Target.Valid(p))Rearm();
            if(openFailed)return;
            NPC target=Target.FindNow(p);if(target==null)return;
            bool lease;
            try{if(!CanPay(p,target,out lease))return;}
            catch{openFailed=true;host.Report("护士费用无法确认，未执行治疗。");return;}
            if(!host.AdmitInteraction(p) || !Target.Valid(p) || !Need(p))return;
            if(!host.Items.World.OwnsSessionPlayer(p) || unsettledNeed)return;
            refused=false;
            long generation=host.Runtime.Generation,current=++token;
            if(lease && (!payment.Capture(p) || !host.Items.Ownership.TryBeginRecovery(generation,payment.Slots,current)))return;
            bool callStarted=false,completed=false,debitObserved=false;paid=false;payCalls=0;settingsRevision=host.Services.Revision;
            try
            {
                if(!host.Dialog.Open(p,Target) || !host.Dialog.Owns || !Target.Valid(p) || !Need(p) || lease && !payment.Unchanged(p))return;
                expectedCost=Main.GetNurseHealCost();
                if(expectedCost<0 || !payment.Balance(p,out long funds) || funds<expectedCost || expectedCost>0 && !lease)return;
                Executing=true;callStarted=true;
#if DEBUG
                NativeCalls++;
#endif
                try{Main.NPCChatText_DoNurseHeal(expectedCost);}
                finally
                {
                    // A throw can follow either the debit or the entire
                    // treatment. Read the raw balance and actual need even
                    // when the native call did not return normally.
                    if(expectedCost==0)zeroPrice=true;
                    else
                    {
                        unsettledNeed=true;
                        if(generation==host.Runtime.Generation && ReferenceEquals(p,host.Player) && payment.Balance(p,out long after))
                        {
                            debitObserved=payCalls==1 && funds-after==expectedCost;
                            completed=debitObserved && !Need(p);
                            if(completed)unsettledNeed=false;
                            // A prefix veto (zero admitted calls) can be a new
                            // slot lock. Do not latch a native refusal for it.
                            else if(!paid && funds==after){refused=payCalls!=0;unsettledNeed=false;}
                        }
                    }
                }
                if(completed)host.Dialog.Success(preserveMountInput:true);
            }
            catch(Exception error)
            {
#if DEBUG
                LastFailure=error;
#endif
                host.Items.BusinessReport?.Report("recovery","nurse",error,completed?"treated":debitObserved?"paid-not-treated":unsettledNeed?"debit-unconfirmed":"not-paid");
                if(!callStarted)openFailed=true;
                if(!unsettledNeed)host.Report(completed?"护士已收费并完成治疗，对话中断。":"护士服务中断，请查看原版对话。");
            }
            finally
            {
                Executing=false;
                if(lease)host.Items.Ownership.EndRecovery(generation,payment.Slots,current);
                if(unsettledNeed)host.Report(debitObserved
                    ?"护士已收费，治疗未完成。请手动处理，恢复后可再次自动治疗。"
                    :"护士扣款或治疗结果未确认。请先核对，恢复后可再次自动治疗。");
                host.Items.World.InvalidateObservation();
            }
        }
        internal bool BeforePayment(Player p,long cost,int currency)
        {
            // Opening/quoting may re-enter other hooks. Only the still-owned
            // target and unchanged physical accounts may reach the debit.
            return ReferenceEquals(p,host.Player) && host.Dialog.Owns && Target.Valid(p) && Need(p) &&
                host.Services.Ready && host.Services.Revision==settingsRevision && host.Services.Value.Nurse &&
                host.Input.CanRunAutomaticActions && !Main.gamePaused && !Main.mapFullscreen && !Main.ServerSideCharacter &&
                !p.dead && !p.isOperatingAnotherEntity && host.Items.World.OwnsSessionPlayer(p) && !Main.LocalPlayerHasPendingInventoryActions() &&
                payment.Unchanged(p) && currency==-1 && cost==expectedCost && ++payCalls==1;
        }
        internal void Paid(bool success){paid=success;}
    }
}
