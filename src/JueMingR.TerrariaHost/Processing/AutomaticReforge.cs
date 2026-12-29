using System;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.Localization;

namespace JueMingR.TerrariaHost.Processing
{
    // Draw supplies the original quote/geometry. Only Update advances automatic
    // payment and roll; the native manual button is gated before its debit.
    internal sealed partial class AutomaticReforge
    {
        private readonly HostProcessing host;
        private readonly ReforgePayment payment;
        private readonly Action release;
        internal readonly ReforgeTargets Targets;
        private bool down,owned,tail,manual,executing,prefixApplied,paid,pressReady;
        private Item item;
        private NPC npc;
        private GameCulture culture;
        private long revision,pressMapping=-1,spentFrame=-1,token,nextToken,session;
        private int type,stack,pressPrefix,pressValue,pressX,pressY,pressWidth,pressHeight;
        private float pressScale;
        private bool quoteReady,quoteDiscount;
        private long quote,quoteMapping;
        private Item quotedItem;
        private int quotedType,quotedPrefix,quotedValue,quotedStack,cx,cy,radius,width,height;
        private float quoteAdjustment,scale;
        internal Exception Failure {get;private set;}
        internal bool Executing {get{return executing;}}
        internal AutomaticReforge(HostProcessing host){this.host=host;payment=new ReforgePayment(host);Targets=new ReforgeTargets(host);release=ReleasePress;}
        private bool Valid(bool retain=false)
        {
            Player p=host.Player;
            return host.Value(2) && (retain?host.Retain(p):host.Admit(p)) && Main.playerInventory && Main.InReforgeMenu && !Main.InGuideCraftMenu && Main.npcShop==0 &&
                p.chest==-1 && p.talkNPC>=0 && p.talkNPC<Main.npc.Length && Main.npc[p.talkNPC]!=null && Main.npc[p.talkNPC].active && Main.npc[p.talkNPC].type==107 &&
                CurrentItem?.IsAir==false && Main.mouseItem!=null && Main.mouseItem.IsAir && !PlayerInput.IgnoreMouseInterface && (host.BankGuardsReady?.Invoke()??false);
        }
        private bool Same(){return ReferenceEquals(item,CurrentItem) && item.type==type && item.stack==stack && host.Settings[2].Revision==revision &&
            ReferenceEquals(culture,Language.ActiveCulture) && host.Player!=null && host.Player.talkNPC>=0 && ReferenceEquals(npc,Main.npc[host.Player.talkNPC]);}
        // The payment hook remains installed after a local or common failure.
        // Only the focused native release ends the old press. Never roll, pay
        // or depend on session admission from this input-only callback.
        private void ReleasePress()
        {
            host.Input.ProcessingLeftRelease=null;
            down=owned=tail=manual=pressReady=false;item=null;npc=null;pressMapping=-1;
        }
        internal void Update()
        {
            bool now=PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed;
            // Focus-loss pseudo releases cannot create another manual allowance.
            if(!now && host.Input.CanStartActions){down=false;Companions?.SaveForgeResult();return;}
            if(!down && host.Input.CanStartActions)
            {
                down=true;pressMapping=host.Input.Mapping;pressReady=now && Valid();
                if(pressReady)
                {
                    host.Input.ProcessingLeftRelease=release;
                    // Freeze the press identity before Draw supplies its first
                    // quote. A late observation must not adopt a changed target.
                    item=CurrentItem;type=item.type;stack=item.stack;pressPrefix=item.prefix;pressValue=item.value;
                    pressX=host.Input.PhysicalMapX;pressY=host.Input.PhysicalMapY;pressScale=Main.UIScale;
                    pressWidth=(int)PlayerInput.OriginalScreenSize.X;pressHeight=(int)PlayerInput.OriginalScreenSize.Y;
                    npc=Main.npc[host.Player.talkNPC];culture=Language.ActiveCulture;revision=host.Settings[2].Revision;
                }
            }
            if((owned || pressReady || manual) && (!Valid(true) || !Same())){Stop();pressReady=manual=false;}
            if(pressReady && !SamePress()){Stop();pressReady=false;}
            // Quotes/manual ownership may arrive from Draw while paused. Only
            // the repeated paid action requires this epoch's actual world step.
            if(!now || tail || !Valid() || !FreshQuote() || !host.Input.CanRunAutomaticActions)return;
            OwnPress();
            if(!owned)return;
            // Vanilla's top-tier pause belongs to its manual button. This owned
            // loop continues until our target matches, without clearing that field.
            if(spentFrame==host.Input.Frame)return;
            long cost=quote;quoteReady=false;
            if (item == Companions?.ForgeItem)
            {
                spentFrame = host.Input.Frame;
                RollCompanion(true);
                return;
            }
            if(Pay(host.Player,cost,-1))
            {try{ReforgeHooks.Roll();}catch(Exception error){if(executing)Fail(error);}}
        }
        internal bool Observe(bool hovered,int x,int y,int halfSize,long nativeCost)
        {
            if(!Valid(true)){quoteReady=false;return hovered;}
            var p=host.Player;quotedItem=CurrentItem;quotedType=quotedItem.type;quotedPrefix=quotedItem.prefix;quotedValue=quotedItem.value;quotedStack=quotedItem.stack;
            quote=nativeCost;quoteMapping=host.Input.Mapping;quoteDiscount=p.discountAvailable;quoteAdjustment=p.currentShoppingSettings.PriceAdjustment;
            // Main.screenWidth/Height change domains during native UI Draw.
            // Compare the physical viewport in both Draw and Update instead.
            cx=x;cy=y;radius=halfSize;scale=Main.UIScale;width=(int)PlayerInput.OriginalScreenSize.X;height=(int)PlayerInput.OriginalScreenSize.Y;quoteReady=true;
            // Frame skip can run several Updates before the first Draw. Keep
            // the initial press point/identity; automatic payment stays in Update.
            if(hovered)OwnPress();
            return hovered;
        }
        private void OwnPress()
        {
            if(owned || tail || !pressReady || !Valid(true) || PlayerInput.MouseInfo.LeftButton!=ButtonState.Pressed)return;
            if(!Same() || !SamePress()){Stop();pressReady=false;return;}
            if(!FreshQuote())return;
            // A later quote may confirm an original press on this button, never
            // promote a held press that started outside and then slid onto it.
            int x=(int)(pressX*(1f/scale)),y=(int)(pressY*(1f/scale));
            if(x<=cx-radius || x>=cx+radius || y<=cy-radius || y>=cy+radius){Stop();pressReady=false;return;}
            pressReady=false;
            // A matched initial item keeps one native manual roll. Repeated Draw
            // calls cannot re-arm that allowance after its debit.
            if(Targets.Matches(item)){manual=true;tail=true;return;}
            owned=true;
        }
        private bool SamePress(){return item.prefix==pressPrefix && item.value==pressValue && pressScale==Main.UIScale &&
            pressWidth==(int)PlayerInput.OriginalScreenSize.X && pressHeight==(int)PlayerInput.OriginalScreenSize.Y;}
        private bool FreshQuote()
        {
            var p=host.Player;var current=CurrentItem;
            if(!quoteReady || host.Input.Mapping-quoteMapping>1 || host.Input.Mapping<quoteMapping || !ReferenceEquals(quotedItem,current) ||
                current.type!=quotedType || current.prefix!=quotedPrefix || current.value!=quotedValue || current.stack!=quotedStack ||
                (current==Main.reforgeItem ? quoteDiscount!=p.discountAvailable || quoteAdjustment!=p.currentShoppingSettings.PriceAdjustment : quote!=Companions?.ForgePrice) ||
                scale!=Main.UIScale || width!=(int)PlayerInput.OriginalScreenSize.X || height!=(int)PlayerInput.OriginalScreenSize.Y)return false;
            int x=(int)(host.Input.PhysicalMapX*(1f/scale)),y=(int)(host.Input.PhysicalMapY*(1f/scale));
            return x>cx-radius && x<cx+radius && y>cy-radius && y<cy+radius;
        }
        internal bool NativePayment(Player p,long cost,int currency)
        {
            if(manual)
            {
                // The native Draw button may consume the original single click
                // in an empty outer epoch. Only real mappings age that click;
                // the native release/cooldown gate remains outside this seam.
                if(!ReferenceEquals(p,host.Player) || !Valid(true) || !Same() || !FreshQuote() || cost!=quote || currency!=-1 || pressMapping!=host.Input.Mapping || PlayerInput.MouseInfo.LeftButton!=ButtonState.Pressed)return false;
                manual=false;quoteReady=false;
                return p.BuyItem(cost,currency);
            }
            return !owned && !tail && p.BuyItem(cost,currency);
        }
        internal bool Pay(Player p,long quote,int currency)
        {
            if(!owned)return false;
            if(executing || spentFrame==host.Input.Frame || !Valid() || !Same() || Targets.Matches(item) || quote<0 || currency!=-1 || PlayerInput.MouseInfo.LeftButton!=ButtonState.Pressed)return false;
            if(!payment.Capture(p))return false;
            session=host.Runtime.Generation;token=++nextToken;
            if(!host.Items.Ownership.TryBeginProcessing(session,payment.Slots,token))return false;
            executing=true;paid=prefixApplied=false;spentFrame=host.Input.Frame;
            try
            {
                // BuyItem alone decides affordability and makes change. A
                // refusal consumes this hold, never an automatic retry.
                if(!p.BuyItem(quote,currency)){Stop();Finish();return false;}
                paid=true;return true;
            }
            catch(Exception error){Fail(error,payment.Debited(p,quote));return false;}
        }
        // A successful Prefix return is the boundary even when the new ID
        // equals the old one. Popup, sound and particle failures occur later.
        internal void PrefixReturned(bool applied)
        {if(executing && paid && ReferenceEquals(item,Main.reforgeItem))prefixApplied=applied;}
        internal void Rolled(Exception error)
        {
            if(!executing)return;
            if(error!=null || !paid || !prefixApplied || !Same()){Fail(error);return;}
            // A same-prefix roll is a real paid result, not a failed attempt.
            if(Targets.Matches(item))Stop();Finish();
        }
        internal void DrawEnded(Exception error){if(error!=null)quoteReady=false;}
        private void Stop(){owned=false;tail=true;Companions?.SaveForgeResult();}
        private void Fail(Exception error,bool debitObserved=false)
        {
            Failure=error;Stop();quoteReady=false;
            string message=prefixApplied && ReferenceEquals(item,Main.reforgeItem)
                ?"重铸已生效，提示中断。松开后可再次按住重铸。"
                :paid || debitObserved?"重铸已扣款，前缀未确认。请先查看物品，松开后可重新操作。"
                :"重铸扣款未确认。请先核对钱币，松开后可重新操作。";
            string outcome=prefixApplied && ReferenceEquals(item,Main.reforgeItem)?"prefix-applied":
                paid || debitObserved?"paid-prefix-unconfirmed":"debit-unconfirmed";
            Finish();host.Report(message);
            if(error!=null)host.BusinessReport?.Report("processing","reforge",error,outcome);
        }
        private void Finish()
        {
            host.Items.Ownership.EndProcessing(session,payment.Slots,token);
            executing=paid=prefixApplied=false;host.Items.World.InvalidateObservation();
        }
        internal void Reset(bool fresh)
        {
            if(executing)Fail(null);
            // Carry only an already owned click across a world edge. A raw
            // button held elsewhere cannot create a new native-payment veto.
            tail=tail || owned || manual;
            quoteReady=owned=pressReady=manual=false;item=null;npc=null;pressMapping=-1;
            down=tail || PlayerInput.MouseInfo.LeftButton==ButtonState.Pressed;
            if(fresh)Failure=null;
        }
    }
}
