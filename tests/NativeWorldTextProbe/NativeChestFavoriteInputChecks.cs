using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeChestFavoriteInputChecks
    {
        private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;

        internal static void SetMarks(object context, Chest chest, bool enable, params int[] slots)
        {
            if (enable)
            {
                NativeChestFavoriteChecks.Enabled(context, true);
                NativeChestFavoriteChecks.Ready(context, chest);
            }
            var player = Main.LocalPlayer;
            int previous = player.chest;
            try
            {
                player.chest = chest.index;
                foreach (int slot in slots) NativeChestFavoriteChecks.Toggle(context, chest.item, slot);
            }
            finally { player.chest = previous; }
            if (!enable) NativeChestFavoriteChecks.Enabled(context, false);
        }

        internal static void Run(object context, Chest chest)
        {
            var input = Get(context, "Input");
            var assembly = context.GetType().Assembly;
            var slots = assembly.GetType("JueMingR.TerrariaHost.ChestFavorites.FavoriteSlots", true);
            var lookup = slots.GetMethod("For", Static, null, new[] { typeof(Chest) }, null);
            object Layout(Chest target) => lookup.Invoke(null, new object[] { target });
            bool Mark(int slot) => (bool)Call(Layout(chest), "IsMarked", slot);
            var player = Main.LocalPlayer;
            var key = Main.FavoriteKey;
            var oldMouse = Main.mouseItem;
            var oldMirror = player.inventory[58];
            var oldBank = player.bank.item[0];
            var oldItem = chest.item[191];
            var oldEmpty = chest.item[190];
            bool open = Main.playerInventory;
            var claim = GetOptional(input, "ClaimsReadOnlyGesture");
            var demand = GetOptional(input, "ReadOnlyGestureDemand");
            var focus = Get(input, "foregroundWindow");
            List<string> Sample(bool down, params Keys[] keys)
            {
                Main.keyState = new KeyboardState(keys);
                PlayerInput.MouseInfo = new MouseState(200, 200, 0, down ? ButtonState.Pressed : ButtonState.Released,
                    ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
                PlayerInput.Triggers.Reset();
                var tokens = new List<string>();
                if (down) tokens.Add("Mouse1");
                Call(input, "BeginUpdate"); Call(input, "AfterNativeMouse", tokens);
                Call(input, "AfterMapping"); Call(input, "AfterKeyboardRefresh");
                Main.mouseLeft = tokens.Count != 0;
                Main.mouseRight = false;
                Main.mouseLeftRelease = true;
                Main.cursorOverride = -1;
                return tokens;
            }
            void Press(Item[] items, int area, int slot, Keys modifier)
            {
                Sample(false); Sample(true, modifier);
                ItemSlot.Handle(items, area, slot);
            }
            try
            {
                player.chest = chest.index;
                Main.playerInventory = true;
                Main.mouseItem = new Item();
                Main.FavoriteKey = Keys.LeftAlt;
                chest.item[190] = new Item();
                var wood = chest.item[191] = new Item(ItemID.Wood) { stack = 17 };
                Press(chest.item, 3, 190, Keys.LeftAlt);
                Require(Mark(190) && !Mark(191) && Main.mouseItem.IsAir && chest.item[190].IsAir,
                    "actual empty scrolled chest cell toggled without an item");
                var tail = Sample(true, Keys.LeftAlt);
                ItemSlot.Handle(chest.item, 3, 191);
                Require(tail.Count == 0 && !Mark(191) && ReferenceEquals(wood, chest.item[191]) && Main.mouseItem.IsAir,
                    "the same physical hold cannot leak to a second slot");
                Main.FavoriteKey = Keys.RightAlt;
                // Frame skip: no ItemSlot.Handle or native release update
                // between the two real input mappings of the physical hold.
                Sample(false); Sample(true, Keys.RightAlt); Sample(true, Keys.RightAlt);
                Require(!(bool)Call(Get(input, "Hotkeys"), "IsNew", 256) && Main.mouseLeft && Main.mouseLeftRelease,
                    "the hotkey edge has expired while native Draw still awaits the first press");
                ItemSlot.Handle(chest.item, 3, 191);
                Require(Mark(191) && !wood.favorited && wood.stack == 17 && Main.mouseItem.IsAir &&
                    ReferenceEquals(wood, chest.item[191]), "a skipped Draw still marks the occupied cell without taking it");
                Require(Sample(true, Keys.RightAlt).Count == 0, "a delayed mark owns the rest of its physical hold");
                ItemSlot.Handle(chest.item, 3, 190);
                Require(Mark(190), "dragging a delayed mark over a second cell never toggles twice");
                Background(assembly, chest);
                Set(input, "ReadOnlyGestureDemand", (Func<bool>)(() => true));
                Set(input, "ClaimsReadOnlyGesture", (Func<int,int,int>)((held, pressed) => pressed & 1));
                Sample(false); Sample(true, Keys.LeftShift, Keys.RightAlt); Sample(true, Keys.LeftShift, Keys.RightAlt);
                ItemSlot.Handle(chest.item, 3, 191);
                Require(((int)Get(input, "ReadOnlyMouseMask") & 1) != 0 && Mark(191) && Main.mouseItem.IsAir,
                    "an earlier read-only gesture owns this press");
                Set(input, "ClaimsReadOnlyGesture", claim); Set(input, "ReadOnlyGestureDemand", demand);
                Sample(false); Sample(true, Keys.RightAlt);
                player.chest = -2; Sample(true, Keys.RightAlt);
                player.chest = chest.index; Sample(true, Keys.RightAlt);
                ItemSlot.Handle(chest.item, 3, 191);
                Require(Mark(191) && Main.mouseItem.IsAir && ReferenceEquals(wood, chest.item[191]),
                    "leaving and returning to the same chest cancels instead of replaying a press");
                Sample(false); Sample(true, Keys.RightAlt);
                Set(input, "foregroundWindow", (Func<IntPtr>)(() => IntPtr.Zero));
                Sample(true, Keys.RightAlt);
                Set(input, "foregroundWindow", focus);
                Sample(true, Keys.RightAlt);
                ItemSlot.Handle(chest.item, 3, 191);
                Require(Mark(191) && Main.mouseItem.IsAir && ReferenceEquals(wood, chest.item[191]),
                    "reactivation with a held mouse cannot take or toggle the old target");
                Sample(false);
                Press(chest.item, 3, 191, Keys.RightAlt);
                Press(chest.item, 3, 190, Keys.RightAlt);
                Require(!Mark(191) && !Mark(190), "fresh presses clear both marks");

                player.chest = -2;
                NativeChestFavoriteChecks.Ready(context, player.bank);
                var bank = player.bank.item;
                bank[0] = new Item(ItemID.GoldCoin);
                Press(bank, 4, 0, Keys.RightAlt);
                int Remembered() => (int)Call(Layout(player.bank), "CoinType", 0);
                Require(Remembered() == ItemID.GoldCoin, "mark records the current piggy denomination");
                Press(bank, 4, 0, Keys.None);
                Require(bank[0].IsAir && Main.mouseItem.type == ItemID.GoldCoin && Remembered() == ItemID.GoldCoin,
                    "a genuine native withdrawal preserves its empty coin position");
                Main.mouseItem = new Item(ItemID.SilverCoin);
                Press(bank, 4, 0, Keys.RightAlt);
                Require(bank[0].type == ItemID.SilverCoin && Main.mouseItem.IsAir && Remembered() == ItemID.SilverCoin,
                    "carried currency wins over the favorite gesture and changes memory only on placement");
                Main.mouseItem = new Item(ItemID.Wood);
                Press(bank, 4, 0, Keys.RightAlt);
                Require(bank[0].type == ItemID.Wood && Main.mouseItem.type == ItemID.SilverCoin && Remembered() == 0 &&
                    (bool)Call(Layout(player.bank), "IsMarked", 0), "ordinary replacement clears only the denomination");
                NativeChestFavoriteChecks.Toggle(context, bank, 0);
            }
            finally
            {
                Set(input, "foregroundWindow", focus);
                Set(input, "ClaimsReadOnlyGesture", claim); Set(input, "ReadOnlyGestureDemand", demand);
                Sample(false);
                player.bank.item[0] = oldBank;
                player.inventory[58] = oldMirror;
                chest.item[190] = oldEmpty; chest.item[191] = oldItem;
                player.chest = chest.index;
                Main.mouseItem = oldMouse;
                Main.FavoriteKey = key;
                Main.playerInventory = open;
            }
        }

        private static void Background(Assembly assembly, Chest chest)
        {
            var type = assembly.GetType("JueMingR.TerrariaHost.ChestFavorites.FavoriteInputHooks", true);
            var draw = (Func<Texture2D,Item[],int,int,Texture2D>)Delegate.CreateDelegate(
                typeof(Func<Texture2D,Item[],int,int,Texture2D>), type.GetMethod("Background", Static));
            var favorite = TextureAssets.InventoryBack10;
            var selected = TextureAssets.InventoryBack14;
            try
            {
                var original = NativeTargetMotionInputChecks.CpuTexture(52, 52).Value;
                TextureAssets.InventoryBack14 = NativeTargetMotionInputChecks.CpuTexture(52, 52);
                for (int pack = 0; pack < 2; pack++)
                {
                    TextureAssets.InventoryBack10 = NativeTargetMotionInputChecks.CpuTexture(52, 52);
                    var skin = TextureAssets.InventoryBack10.Value;
                    Require(draw(original, chest.item, 3, 190) == skin && draw(original, chest.item, 3, 191) == skin &&
                        draw(original, chest.item, 3, 189) == original && draw(original, chest.item, 4, 190) == original,
                        "live native favorite background for both filled and empty cells, pack " + pack);
                }
            }
            finally { TextureAssets.InventoryBack10 = favorite; TextureAssets.InventoryBack14 = selected; }
        }
    }
}
