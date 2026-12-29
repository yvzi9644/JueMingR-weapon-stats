using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.GameContent.UI.Elements;
using Terraria.UI;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.Companions
{
    internal static partial class CompanionHooks
    {
        private static void InstallResearch()
        {
            Harmony.Patch(AccessTools.DeclaredMethod(typeof(UIItemSlot), "DrawSelf"), prefix: Hook(nameof(ResearchSlotBefore)));
            Harmony.Patch(AccessTools.DeclaredMethod(typeof(UICreativeInfiniteItemsDisplay), "descriptionText_OnUpdate"),
                prefix: Hook(nameof(ResearchTextBefore)));
            Harmony.Patch(AccessTools.DeclaredMethod(typeof(CreativeUI), nameof(CreativeUI.SacrificeItem),
                new[] { typeof(int).MakeByRefType() }), prefix: Hook(nameof(ResearchButtonBefore)));
        }

        // This is the native research element's own hit test. Do not populate
        // _itemSlotsForUI: vanilla returns its contents to the human on close.
        private static bool ResearchSlotBefore(UIItemSlot __instance, SpriteBatch __0, Item[] ____itemArray,
            int ____itemSlotContext, int ____itemIndex)
        {
            if (____itemSlotContext != 30 || ____itemIndex != 0 || host?.HasItemGesture != true) return true;
            bool hover = __instance.IsMouseHovering && !Main.blockMouse;
            bool click = hover && Main.mouseLeft && Main.mouseLeftRelease && !PlayerInput.IgnoreMouseInterface &&
                !Main.blockInput && !Main.drawingPlayerChat && !PlayerInput.WritingText &&
                Main.CurrentInputTextTakerOverride == null && host.CanClaimNativeSlot(false);
            if (!host.ResearchView(____itemArray, click, out var display)) return true;
            if (hover)
            {
                Main.LocalPlayer.mouseInterface = true;
                if (click) Main.mouseLeftRelease = false;
                if (display != null) ItemSlot.MouseHover(display, ____itemSlotContext);
            }
            Item view = display ?? ____itemArray[0];
            var position = __instance.GetDimensions().Center() - new Vector2(26, 26) * Main.inventoryScale;
            ItemSlot.Draw(__0, ref view, ____itemSlotContext, position);
            return false;
        }

        private static bool ResearchTextBefore(UIElement __0)
        {
            if (host?.ResearchSlotOccupied != true || !(__0 is UIText label)) return true;
            string text = host.ResearchDescription();
            if (text == null) return true;
            if (label.Text != text) label.SetText(text);
            return false;
        }

        private static bool ResearchButtonBefore(ref int __0, ref CreativeUI.ItemSacrificeResult __result)
        {
            if (host?.ResearchSlotOccupied != true) return true;
            __result = host.ConfirmResearch(out __0);
            return false;
        }
    }
}
