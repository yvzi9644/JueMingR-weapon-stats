using System;
using JueMingR.TerrariaHost.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.UI;

namespace JueMingR.TerrariaHost.Processing
{
    internal sealed partial class AutomaticReforge
    {
        internal HostCompanions Companions;
        private Item CurrentItem => Companions?.ForgeItem ?? Main.reforgeItem;
        private uint companionCooldown;

        private void RollCompanion(bool repeat)
        {
            try
            {
                if (!Companions.RollHeldForge(item,out bool best)) { Stop(); return; }
                // Rebase only on the item returned by this exact committed
                // action. Same-prefix outcomes have already consumed the fee.
                var previous=item;
                item = Companions.ForgeItem;
                availability?.Committed(previous,item);
                if (best) companionCooldown = Main.GameUpdateCount + 60;
                if (repeat && item!=null)AcceptRoll();
                else Stop();
            }
            catch (Exception error)
            {
                Stop();
                host.BusinessReport?.Report("processing","reforge",error,"companion-result-unconfirmed");
                host.Report("队友重铸中断，请核对词缀和双方钱币。");
            }
        }

        // Called only for the hovered projected hammer after Observe. The
        // same physical click cannot pay a second time on a repeated Draw.
        private void ClickCompanionHammer(Item view)
        {
            bool single = host.Value(2) ? manual && companionPress && StillCurrent() && FreshQuote() && pressMapping==host.Input.Mapping :
                !owned && !tail && !host.Settings[2].Busy;
            if (!single || !Main.mouseLeft || !Main.mouseLeftRelease || Main.GameUpdateCount<companionCooldown ||
                !host.Retain(host.Player) || !Companions.CanClaimNativeSlot(false))return;
            Main.mouseLeftRelease = false;
            Companions.ClaimNativeSlot(false);
            manual=quoteReady=false;
            item=view;
            RollCompanion(false);
            // A disabled configuration never acquired the automatic
            // release callback. Main.mouseLeftRelease owns that tail.
            if (host.Input.ProcessingLeftRelease == null) tail=false;
        }

        internal bool DrawCompanionSlot(SpriteBatch batch,Vector2 position,Color light)
        {
            var view = Companions?.ForgeItem;
            if (view == null) return false;
            int x=(int)position.X+70, y=(int)position.Y+40;
            bool hover = !PlayerInput.IgnoreMouseInterface && Main.mouseX>x-15 && Main.mouseX<x+15 &&
                Main.mouseY>y-15 && Main.mouseY<y+15;
            Observe(hover,x,y,15,Companions.ForgePrice);
            if (hover)
            {
                Main.LocalPlayer.mouseInterface = true;
                Main.hoverItemName = "重铸 "+view.AffixName();
                ClickCompanionHammer(view);
                view = Companions.ForgeItem;
                if (view == null) return false;
            }
            else companionCooldown = 0;
            ItemSlot.Draw(batch,ref view,5,position,light);
            if (Main.mouseX>=position.X && Main.mouseX<=position.X+52*Main.inventoryScale &&
                Main.mouseY>=position.Y && Main.mouseY<=position.Y+52*Main.inventoryScale && !PlayerInput.IgnoreMouseInterface)
                ItemSlot.MouseHover(view,5);
            // Cover the empty-slot prompt only. The separate projection never
            // enters Main.reforgeItem, even for the duration of this draw.
            batch.Draw(TextureAssets.MagicPixel.Value,new Rectangle(x-22,y-42,397,60),new Color(33,43,75));
            var hammer=TextureAssets.Reforge[hover?1:0].Value;
            batch.Draw(hammer,new Vector2(x,y),null,Color.White,0,hammer.Size()/2,1,SpriteEffects.None,0);
            ForgeText(batch,Companions.ForgeLabel,x-18,y-40,390);
            ForgeText(batch,Companions.ForgeTotal,x+22,y-12,348);
            return true;
        }

        private static void ForgeText(SpriteBatch batch,string label,int x,int y,int width)
        {
            var font=FontAssets.MouseText.Value;
            float scale=Math.Min(.85f,width/Math.Max(1,font.MeasureString(label).X));
            Utils.DrawBorderStringFourWay(batch,font,label,x,y,Color.White,Color.Black,Vector2.Zero,scale);
        }
    }
}
