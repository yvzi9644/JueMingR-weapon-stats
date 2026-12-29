using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Fishing;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A single native press, never a second activity or a scheduled
        // recast. The existing fishing line observes any retired floats and
        // remains the only authority for returning to the bank and casting.
        internal sealed class BorrowedTool
        {
            internal int Slot, Previous, Type, Stack, Direction, Generation;
            internal Item Source, Original;
            internal FishingActivity Activity;
            internal NPC Critter;
            internal Point WetCell;
            internal bool Staged;
            internal uint Tick;
        }

        private bool ToolSlotAvailable(Actor a, int slot) =>
            !TaskChestSourceHeld(a, slot) &&
            SupplyAdmitted(a, a.Body.inventory, 0, slot, ownsSelected: a.Body.selectedItem == slot);

        private static bool CanBorrowTool(Actor a)
        {
            var p = a.Body;
            return FishingHandFree(p) && !p.channel && !p.selectedItemState.HasActiveOverride &&
                p.selectedItem >= 0 && p.selectedItem < CompanionBehavior.MainInventorySlots &&
                !a.TileReachPending && !p.IsStackingItems() && a.Supplies.Once == null &&
                a.Supplies.HeldOnce == null && a.Supplies.RestoreSelection < 0 && a.TaskWorldHand == null &&
                !a.FishingLine.Ending && !a.FishingLine.RestoreGear && a.FishingLine.Gear.ManualLoadout < 0 &&
                !a.DrainingActions && !a.Closing && !a.Faulted;
        }

        private static bool StageTool(Actor a, int slot, Vector2 aim, NPC critter = null, Point wet = default)
        {
            var p = a.Body;
            var source = p.inventory[slot];
            var tool = new BorrowedTool
            {
                Slot = slot, Source = source, Type = source.type, Stack = source.stack,
                Previous = p.selectedItem, Original = p.HeldItem, Activity = a.Fishing,
                Critter = critter, Generation = critter?.generation ?? 0, WetCell = wet,
                Direction = aim.X < p.Center.X ? -1 : 1, Tick = Main.GameUpdateCount
            };
            a.Tool = tool;
            p.selectedItemState.Select(slot);
            a.Aim = aim;
            p.controlUseItem = tool.Staged = p.selectedItem == slot && !p.selectedItemState.HasBufferedChange;
            return true;
        }

        private static void ReturnBorrowedTool(Actor a)
        {
            var tool = a.Tool;
            if (tool == null) return;
            tool.Staged = false;
            var p = a.Body;
            if (p.selectedItem == tool.Slot && !p.selectedItemState.HasBufferedChange && !p.dead &&
                !p.selectedItemState.HasActiveOverride && ReferenceEquals(tool.Activity, a.Fishing) &&
                ReferenceEquals(tool.Original, p.inventory[tool.Previous]) && tool.Previous != tool.Slot)
            {
                if (!FreeHand(p)) return;
                p.selectedItemState.Select(tool.Previous);
            }
            a.Tool = null;
        }

        private bool CanChum(Actor a)
        {
            var activity = a.Fishing;
            var line = a.FishingLine;
            if (activity == null || !a.Preferences.Fishing.Chum || activity.Duke != null ||
                activity.Defending || activity.Threats.Danger || FishingPagePauses(a) ||
                line.Bobbers.Count != 0 || line.Issued != FishingHand.None || !RodCurrent(a) ||
                !CanBorrowTool(a)) return false;
            FishingActivityBait(a, out int power, out int bait);
            return power > 0 && bait != ItemID.TruffleWorm;
        }

        private bool TryChumBeforeCast(Actor a)
        {
            if (a.Tool != null || !CanChum(a)) return false;
            var p = a.Body;
            var wet = a.Fishing.Cast.WetCell;
            for (int i = 0; i < CompanionBehavior.MainInventorySlots; i++)
            {
                var item = p.inventory[i];
                if (item == null || item.type != ItemID.ChumBucket || item.stack <= 0 || !ToolSlotAvailable(a, i)) continue;
                return FishingChum.TryPlan(p, i, wet, out var aim) && StageTool(a, i, aim, wet: wet);
            }
            return false;
        }

        // Player.Update can move or interrupt the actor between Control and
        // ItemCheck. Commit the pond reservation only at the real use edge;
        // both tools still use the actor-scoped vanilla ItemCheck and wire.
        private bool PrepareBorrowedTool(Actor a)
        {
            var tool = a.Tool;
            if (tool == null || !tool.Staged) return false;
            tool.Staged = false;
            var p = a.Body;
            bool allowed = tool.Tick == Main.GameUpdateCount && p.controlUseItem && CanBorrowTool(a) &&
                ReferenceEquals(a.Fishing, tool.Activity) && p.selectedItem == tool.Slot &&
                ReferenceEquals(p.HeldItem, tool.Source) && tool.Source.type == tool.Type &&
                tool.Source.stack == tool.Stack && ToolSlotAvailable(a, tool.Slot);
            if (allowed && tool.Critter != null)
            {
                allowed = CanCaptureNearby(a) && TaskCritterCurrent(tool.Critter, tool.Generation) &&
                    NetReaches(a, tool.Source, tool.Critter, tool.Direction);
                if (allowed) a.Aim = tool.Critter.Center;
            }
            else if (allowed)
            {
                allowed = CanChum(a) && TryFishingAim(a, a.FishingLine.Rod, out _) &&
                    a.Fishing.Cast.WetCell == tool.WetCell &&
                    FishingChum.TryCommit(p, tool.Slot, tool.WetCell, out a.Aim);
                if (allowed) tool.Direction = a.Aim.X < p.Center.X ? -1 : 1;
            }
            if (allowed) p.ChangeDir(tool.Direction);
            else p.controlUseItem = false;
            return true;
        }
    }
}
