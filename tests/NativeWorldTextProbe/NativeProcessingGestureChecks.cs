using System;
using System.Collections.Generic;
using JueMingR.Features.Items;
using JueMingR.Features.Processing;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.UI;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // These are terminal cases in two separate processes. Exercise the real
    // registered owner and the still-installed native gates after it stops.
    internal sealed class NativeProcessingGestureChecks
    {
        private readonly object context, host, input, owner, runtime;
        private readonly Player player;
        private readonly long cost, balance;
        private const int Slot = 12;

        internal NativeProcessingGestureChecks(object context, bool manual)
        {
            this.context = context;
            host = Get(context, "Processing"); input = Get(context, "Input");
            owner = Get(host, "Reforge"); runtime = Get(host, "Runtime"); player = Main.LocalPlayer;
            var settings = (ProcessingSettings[])Get(host, "Settings");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Call(host, "Controls", 0) && (bool)Call(host, "Controls", 2); });
            NativeProcessingUiChecks.Save(settings[0], new ProcessingOptions(true));
            NativeProcessingUiChecks.Save(settings[2], new ProcessingOptions(true, new[] { Lang.prefix[62].Value }));
            NativeProcessingFlowChecks.InitializeShop(); PopupText.ClearAll();
            Main.playerInventory = true; Main.InReforgeMenu = false; player.SetTalkNPC(-1);
            player.itemTime = player.itemAnimation = 0; player.mouseInterface = false; Main.mouseItem.TurnToAir();
            foreach (var item in player.inventory) item.TurnToAir();
            if (!manual)
            {
                var items = Get(host, "Items");
                Call(items, "Change", new ItemAutomationSettings(false, false, true, new int[0], new[] { 2002 }, false));
                NativeQuickItemChecks.Until(() => { Call(items, "PollPreferences"); return (bool)Get(Get(items, "Feature"), "Enabled"); });
                player.inventory[Slot - 1].SetDefaults(3093);
            }
            player.inventory[Slot].SetDefaults(3093); player.inventory[Slot].stack = 4;
            Step(false, false); Step(false, true);
            if (!manual)
            {
                Require(player.inventory[Slot - 1].IsAir, "first consumed slot is still part of this right hold");
                Step(false, true);
                Step(true, true, false);
                Main.mouseItem.SetDefaults(9); Main.mouseLeft = Main.mouseLeftRelease = true;
                ItemSlot.LeftClick(player.inventory, 0, Slot - 1);
                Require(player.inventory[Slot - 1].type == 9 && (int)Get(Get(Get(host, "Items"), "World"), "ManualSlot") == Slot - 1,
                    "independent physical left click records a manual placement in the old bag slot");
                Step(false, true, false);
            }
            Require(player.inventory[Slot].stack == 3, "one original bag consumed before terminal failure");

            // Keep right down while the left button acquires a separate claim.
            Main.npc[0].SetDefaults(107); Main.npc[0].active = true; player.SetTalkNPC(0);
            Main.InReforgeMenu = true; Main.reforgeItem = new Item(); Main.reforgeItem.SetDefaults(53);
            if (manual) Require(Main.reforgeItem.Prefix(62), "matching accessory prefix");
            player.inventory[50] = NativeCoinChecks.Coin(74, 4);
            cost = Main.reforgeItem.value / 3;
            long before = NativeReforgeChecks.Total(player);
            Step(true, true);
            Call(owner, "Observe", true, 120, 310, 15, cost);
            Require((bool)Get(owner, manual ? "manual" : "owned"), "the physical press is owned before failure");
            Require(Pay() == manual, "only a matching manual click pays initially");
            balance = NativeReforgeChecks.Total(player);
            Require(before - balance == (manual ? cost : 0), "exact initial payment");
            // The Journey fixture must open its real menu before common
            // failure. Closing the NPC dialogue does not release either key.
            if (manual) { Main.InReforgeMenu = false; player.SetTalkNPC(-1); }
        }

        internal static void LocalFailure(object context)
        {
            var test = new NativeProcessingGestureChecks(context, false);
            var saved = Get(test.host, "BankGuardsReady");
            int calls = 0;
            Set(test.host, "BankGuardsReady", (Func<bool>)(() => { calls++; throw new InvalidOperationException("isolated processing guard"); }));
            try { test.Step(true, true); }
            finally { Set(test.host, "BankGuardsReady", saved); }
            Require(calls == 1, "registered processing update encountered one guard failure");
            test.CheckRelease(false);
        }

        private void Step(bool left, bool right, bool shift = true)
        {
            Call(input, "BeginUpdate");
            var up = ButtonState.Released; var down = ButtonState.Pressed;
            Main.keyState = right && shift ? new KeyboardState(Keys.LeftShift) : default(KeyboardState);
            PlayerInput.MouseInfo = new MouseState(120, 310, 0, left ? down : up, up, right ? down : up, up, up);
            PlayerInput.Triggers.Reset(); PlayerInput.Triggers.Current.MouseLeft = left;
            PlayerInput.Triggers.Current.MouseRight = right; PlayerInput.Triggers.Update();
            Main.mouseLeft = left; Main.mouseRight = right;
            Call(input, "AfterNativeMouse", new List<string>()); Call(input, "AfterMapping"); Call(input, "AfterKeyboardRefresh");
            NativeQuickItemChecks.BeginWorldStep(); Call(context, "UpdateRuntime");
        }

        private bool Pay() => (bool)Call(owner, "NativePayment", player, cost, -1);
        private void RightClick()
        {
            Main.mouseRight = Main.mouseRightRelease = true;
            ItemSlot.RightClick(player.inventory, 0, Slot);
        }
        private void StillOwned(string phase)
        {
            Require(!Pay() && balance == NativeReforgeChecks.Total(player), phase + " cannot pay twice");
            RightClick();
            Require(player.inventory[Slot].stack == 3, phase + " cannot open a second bag");
        }

        internal void CheckRelease(bool common)
        {
            Require((bool)Call(runtime, "IsFeatureFailed", host) && (bool)Get(runtime, "HasFailed") == common, "expected terminal failure scope");
            StillOwned("held");
            Step(true, true, false); StillOwned("released Shift but not right");
            Call(input, "BeginUpdate"); Call(context, "UpdateRuntime"); StillOwned("empty update");
            var foreground = Get(input, "foregroundWindow");
            Set(input, "foregroundWindow", (Func<IntPtr>)(() => IntPtr.Zero));
            try
            {
                Step(false, false); Require(!(bool)Get(input, "SampleFocused"), "unfocused synthetic release");
                Call(input, "BeginUpdate");
                Require(FocusHelper.IsSelectedApplication && !(bool)Call(input, "RestrictNativePermission", true), "native mouse read denied despite selected application");
            }
            finally { Set(input, "foregroundWindow", foreground); }
            PlayerInput.MouseInfo = default(MouseState); Main.keyState = default(KeyboardState);
            Call(input, "AfterNativeMouse", new List<string>()); Call(input, "AfterMapping"); Call(input, "AfterKeyboardRefresh");
            Require((bool)Get(input, "IsFocused") && !(bool)Get(input, "SampleFocused") && (bool)Get(input, "rearming"), "same-frame focus regain cannot authenticate synthetic neutral");
            Step(true, true); StillOwned("unfocused release then held");
            if (!common)
            {
                long generation = (long)Get(runtime, "Generation");
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(System.IO.Path.Combine(Terraria.Program.SavePath, "next.wld"), false) { UniqueId = Guid.NewGuid() };
                Step(true, true);
                Require((long)Get(runtime, "Generation") > generation, "real session edge after owner failure");
                StillOwned("same held press across worlds");
            }
            Step(false, false); Require((bool)Get(input, "SampleFocused"), "trusted release without owner update");
            Step(true, false);
            if (common)
            {
                // The common runtime retains session-end callbacks, even
                // though no new owner will be admitted on the other side.
                Require((bool)Get(runtime, "HasRetainedSession"), "held ordinary click before terminal session end");
                Main.ActiveWorldFileData = new Terraria.IO.WorldFileData(System.IO.Path.Combine(Terraria.Program.SavePath, "other.wld"), false) { UniqueId = Guid.NewGuid() };
                Step(true, false);
                Require(!(bool)Get(runtime, "HasRetainedSession") && !(bool)Get(owner, "tail"), "unowned held left cannot become a veto on session end");
                Main.InReforgeMenu = true; player.SetTalkNPC(0);
            }
            Require(Pay() && balance - NativeReforgeChecks.Total(player) == cost, "fresh manual payment after failure");
            Main.InReforgeMenu = false; player.SetTalkNPC(-1);
            Step(false, true); RightClick();
            Require(player.inventory[Slot].stack == 2 && (bool)Call(runtime, "IsFeatureFailed", host), "one fresh native right click without restarting owner");
            Console.WriteLine("PASS stopped processing (" + (common ? "shared" : "local") + "): retained both holds, trusted release, one fresh native payment and bag.");
        }
    }
}
