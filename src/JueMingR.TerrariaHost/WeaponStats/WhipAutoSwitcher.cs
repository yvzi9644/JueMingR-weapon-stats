using System.Collections.Generic;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Executes a user-configured per-whip swing rotation while holding Left-Click.
    // Example cycle: [Slot 0 x 2] -> [Slot 1 x 1] -> [Slot 2 x 1] -> repeat.
    // Falls back to cycling all hotbar whips (held whip x fallbackHits, then each
    // other hotbar whip x 1) when no custom cycle is configured.
    internal sealed class WhipAutoSwitcher
    {
        private readonly List<WhipCycleStep> activeSteps = new List<WhipCycleStep>(WhipCycleCodec.MaxSteps);
        private bool cycleActive;
        private int returnSlot = -1;
        private int stepIndex;
        private int swingsDone;
        private int lastManagedSlot = -1;
        private int pendingSlot = -1;
        private int prevItemAnimation;

        internal void Reset()
        {
            cycleActive = false;
            returnSlot = -1;
            stepIndex = 0;
            swingsDone = 0;
            lastManagedSlot = -1;
            pendingSlot = -1;
            prevItemAnimation = 0;
            activeSteps.Clear();
        }

        internal static bool IsWhip(Item item)
        {
            return item != null && !item.IsAir && item.type > 0 && item.stack > 0 &&
                item.summon && item.shoot > 0 &&
                item.shoot < ProjectileID.Sets.IsAWhip.Length &&
                ProjectileID.Sets.IsAWhip[item.shoot];
        }

        internal void Update(bool enabled, string cycleSpec, int fallbackHits, bool returnToFirst, bool canInteract)
        {
            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            if (!enabled || !canInteract || player == null || !player.active || player.dead || player.ghost || player.CCed ||
                Main.gameMenu || Main.dedServ || Main.gamePaused || Main.playerInventory ||
                Main.drawingPlayerChat || Main.editSign || Main.editChest || PlayerInput.WritingText ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.blockInput || player.mouseInterface)
            {
                TryRestoreReturnSlot(player, returnToFirst, forceReset: true);
                prevItemAnimation = player != null ? player.itemAnimation : 0;
                return;
            }

            bool focused = Main.instance != null && Main.instance.IsActive && FocusHelper.IsSelectedApplication;
            bool leftHeld = focused && PlayerInput.MouseInfo.LeftButton == ButtonState.Pressed;

            if (!leftHeld)
            {
                TryRestoreReturnSlot(player, returnToFirst, forceReset: false);
                prevItemAnimation = player.itemAnimation;
                return;
            }

            if (!cycleActive)
            {
                int selected = player.selectedItem;
                if (selected >= 0 && selected < 10 && IsWhip(player.inventory[selected]) &&
                    !player.selectedItemState.HasBufferedChange && !player.selectedItemState.HasActiveOverride)
                {
                    if (BuildActiveSteps(player, selected, cycleSpec, fallbackHits))
                    {
                        cycleActive = true;
                        returnSlot = selected;
                        stepIndex = FindStartStepIndex(selected);
                        swingsDone = 0;
                        int startSlot = activeSteps[stepIndex].Slot;
                        if (player.selectedItem != startSlot && player.itemAnimation <= 0 && player.selectedItemState.CanChangeSelectedItemImmediately)
                        {
                            SelectSlot(player, startSlot);
                        }
                        else
                        {
                            lastManagedSlot = player.selectedItem;
                            pendingSlot = -1;
                        }
                    }
                }
                prevItemAnimation = player.itemAnimation;
                return;
            }

            // Wait for our own buffered slot change to take effect before inspecting selectedItem.
            if (pendingSlot >= 0)
            {
                if (player.selectedItem == pendingSlot && !player.selectedItemState.HasBufferedChange)
                {
                    pendingSlot = -1;
                }
                else if (!player.selectedItemState.HasBufferedChange && player.selectedItem != pendingSlot)
                {
                    // Player manually overrode the slot while buffered.
                    Reset();
                }
                prevItemAnimation = player.itemAnimation;
                return;
            }

            // Stop immediately if the player manually switched to another slot.
            if (player.selectedItem != lastManagedSlot)
            {
                Reset();
                prevItemAnimation = player.itemAnimation;
                return;
            }

            // Trigger right when the previous whip swing finishes (before Player.ItemCheck starts the next swing).
            if (prevItemAnimation > 0 && player.itemAnimation <= 0)
            {
                if (!BuildActiveSteps(player, returnSlot, cycleSpec, fallbackHits))
                {
                    TryRestoreReturnSlot(player, returnToFirst, forceReset: true);
                    prevItemAnimation = player.itemAnimation;
                    return;
                }

                if (stepIndex < 0 || stepIndex >= activeSteps.Count)
                {
                    stepIndex = 0;
                    swingsDone = 0;
                }

                swingsDone++;
                WhipCycleStep current = activeSteps[stepIndex];
                if (swingsDone >= current.Hits)
                {
                    swingsDone = 0;
                    stepIndex = (stepIndex + 1) % activeSteps.Count;
                    int nextSlot = activeSteps[stepIndex].Slot;
                    if (nextSlot != player.selectedItem && !player.selectedItemState.HasBufferedChange && !player.selectedItemState.HasActiveOverride)
                    {
                        SelectSlot(player, nextSlot);
                    }
                }
            }

            prevItemAnimation = player.itemAnimation;
        }

        private void SelectSlot(Player player, int slot)
        {
            player.selectedItemState.Select(slot);
            lastManagedSlot = slot;
            pendingSlot = player.selectedItem == slot && !player.selectedItemState.HasBufferedChange ? -1 : slot;
        }

        private bool BuildActiveSteps(Player player, int primarySlot, string cycleSpec, int fallbackHits)
        {
            activeSteps.Clear();
            if (player == null || player.inventory == null || player.inventory.Length < 10) return false;

            List<WhipCycleStep> configured = WhipCycleCodec.Parse(cycleSpec);
            if (configured.Count > 0)
            {
                int distinctSlotsMask = 0;
                for (int i = 0; i < configured.Count; i++)
                {
                    WhipCycleStep step = configured[i];
                    if (step.Slot >= 0 && step.Slot < 10 && IsWhip(player.inventory[step.Slot]))
                    {
                        activeSteps.Add(step);
                        distinctSlotsMask |= (1 << step.Slot);
                    }
                }
                // Need at least 2 distinct whip slots to actually switch.
                return activeSteps.Count >= 2 && (distinctSlotsMask & (distinctSlotsMask - 1)) != 0;
            }

            // Default fallback when user has not configured a custom cycle yet:
            // primarySlot x fallbackHits, then each other hotbar whip x 1.
            if (primarySlot < 0 || primarySlot >= 10 || !IsWhip(player.inventory[primarySlot])) return false;
            activeSteps.Add(new WhipCycleStep(primarySlot, fallbackHits < 1 ? 1 : fallbackHits));
            for (int offset = 1; offset < 10 && activeSteps.Count < WhipCycleCodec.MaxSteps; offset++)
            {
                int slot = (primarySlot + offset) % 10;
                if (IsWhip(player.inventory[slot]))
                {
                    activeSteps.Add(new WhipCycleStep(slot, 1));
                }
            }
            return activeSteps.Count >= 2;
        }

        private int FindStartStepIndex(int selectedSlot)
        {
            for (int i = 0; i < activeSteps.Count; i++)
            {
                if (activeSteps[i].Slot == selectedSlot) return i;
            }
            return 0;
        }

        private void TryRestoreReturnSlot(Player player, bool returnToFirst, bool forceReset)
        {
            if (!cycleActive) return;

            if (!returnToFirst)
            {
                Reset();
                return;
            }

            int targetSlot = activeSteps.Count > 0 ? activeSteps[0].Slot : returnSlot;
            if (player != null && player.active &&
                targetSlot >= 0 && targetSlot < 10 && IsWhip(player.inventory[targetSlot]) &&
                player.selectedItem != targetSlot)
            {
                if (player.itemAnimation <= 0 || forceReset)
                {
                    if ((player.selectedItem == lastManagedSlot || pendingSlot >= 0) &&
                        !player.selectedItemState.HasActiveOverride)
                    {
                        player.selectedItemState.Select(targetSlot);
                    }
                    Reset();
                }
                return;
            }

            Reset();
        }
    }
}
